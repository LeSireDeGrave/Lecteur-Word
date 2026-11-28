using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using LecteurWord.Flow;
using LecteurWord.Platform;

namespace LecteurWord;

public sealed partial class ReaderWindow
{
    DocumentCopyModel? copyModel;
    readonly List<CopyRange> copyPassages=[];
    CopyRange? copyPreview;
    CopyRange[] copyHighlights=[];
    int? copyAnchor,copyCaret;
    int copyEdit=-1;
    bool multipleCopy,plainCopy;

    readonly Dictionary<ComposedPage,(CopyRange Range,PageRect Rect,bool Rtl)[]> copyPageCoordinates=new(ReferenceEqualityComparer.Instance);

    internal IReadOnlyList<CopyRange> CopyPassages=>copyPassages;

    void ResetDocumentCopy(DocumentCopyModel? model)
    {
        StopCopyDrag();
        copyModel=model;copyPageCoordinates.Clear();
        multipleCopy=false;
        ClearCopyPassages();
    }

    void ClearCopyPassages()
    {
        StopCopyDrag();
        copyPassages.Clear();copyPreview=null;copyAnchor=copyCaret=null;copyEdit=-1;
        RefreshCopySelection();
    }

    void RefreshCopySelection()
    {
        IEnumerable<CopyRange> ranges=copyPassages;
        if(copyPreview is {} draft)
            ranges=copyPassages.Where((_,i)=>i!=copyEdit).Append(draft);
        copyHighlights=DocumentCopyModel.Union(ranges);
        UpdateCopyActions();
        UpdateNativeSelection();
        foreach(var target in this.GetVisualDescendants().Where(c=>c is CopyReadingTextOverlay or CopyReadingTableOverlay))
            ((Control)target).InvalidateVisual();
    }

    Task CopySelectionAsync()=>WriteDocumentCopyAsync(copyHighlights);
    Task CopyWholeDocumentAsync()=>copyModel is {} model?WriteDocumentCopyAsync([model.All]):Task.CompletedTask;

    async Task WriteDocumentCopyAsync(IEnumerable<CopyRange> ranges)
    {
        if(copyModel is not {} model||Clipboard is not {} clipboard)return;
        var payload=model.Format(ranges);
        if(payload.Text.Length==0)return;
        try
        {
            await DocumentClipboard.WriteAsync(clipboard,payload,plainCopy);
            status.Text=T("Contenu copié","Content copied");
        }
        catch(Exception error) when(error is InvalidOperationException or IOException or System.Runtime.InteropServices.ExternalException or NotSupportedException)
        { status.Text=T("Copie indisponible","Copy unavailable"); }
    }

    int CopyCurrentPage()
    {
        if(!IsSimplifiedReading)return Math.Max(0,page);
        return ContinuousAnchor() is {} id&&FindPageBlock(id) is {} place?place.Index:Math.Max(0,page);
    }

    async Task CopyPagesAsync(int first,int last)
    {
        if(composition is null||copyModel is null||!ShowsCalculatedPages)return;
        var ranges=new List<CopyRange>();
        for(int i=first;i<=last&&i<composition.Pages.Count;i++)
            foreach(var line in composition.Pages[i].DisplayLines)
            {
                if(line.IsRepeated)continue;
                var coordinates=CopyLineCoordinates(line).Select(c=>c.Range).ToArray();
                if(coordinates.Length>0)ranges.Add(new(coordinates.Min(r=>r.Start),coordinates.Max(r=>r.End)));
            }
        var ordered=DocumentCopyModel.Union(ranges);
        var joined=new List<CopyRange>();
        foreach(var range in ordered)
        {
            if(joined.Count>0&&range.Start<=joined[^1].End+1)joined[^1]=new(joined[^1].Start,range.End);
            else joined.Add(range);
        }
        await WriteDocumentCopyAsync(joined);
    }

    async Task ShowCopyPageRangeAsync()
    {
        if(composition?.Pages.Count is not >0)return;
        int count=composition.Pages.Count, current=Math.Clamp(CopyCurrentPage()+1,1,count);
        var first=new NumericUpDown{Name="CopyFirstPage",Minimum=1,Maximum=count,Value=current,FormatString="0"};
        var last=new NumericUpDown{Name="CopyLastPage",Minimum=1,Maximum=count,Value=current,FormatString="0"};
        var copy=new Button{Content=T("Copier","Copy"),IsDefault=true,HorizontalAlignment=HorizontalAlignment.Right};
        var dialog=TrackDialog(new Window
        {
            Title=T("Copier une plage de pages","Copy a page range"),Width=360,CanResize=false,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new StackPanel{Margin=new Thickness(20),Spacing=10,Children={
                new TextBlock{Text=T("Première page","First page")},first,
                new TextBlock{Text=T("Dernière page","Last page")},last,copy}}
        });
        AutomationProperties.SetName(first,T("Première page","First page"));
        AutomationProperties.SetName(last,T("Dernière page","Last page"));
        copy.Click+=(_,_)=>dialog.Close(true);
        if(await dialog.ShowDialog<bool>(this)&&first.Value is {} a&&last.Value is {} b)
            await CopyPagesAsync((int)Math.Min(a,b)-1,(int)Math.Max(a,b)-1);
    }

    void FocusCopySurface()
    {
        if(IsSimplifiedReading)readingList.Focus();
        else viewport.Focus();
    }

    bool HandleCopyKeys(KeyEventArgs e)
    {
        if(HandleCopyPaletteKeys(e))return true;
        if(copyModel is not {} model||model.All.Empty)return false;
        var focus=FocusManager?.GetFocusedElement() as Control;
        var chain=focus?.GetSelfAndVisualAncestors().ToArray()??[];
        if(chain.Any(v=>v is TextBox or NumericUpDown))return false;
        bool document=chain.Any(v=>ReferenceEquals(v,viewport)||ReferenceEquals(v,readingList)||ReferenceEquals(v,notePane));
        bool control=e.KeyModifiers.HasFlag(KeyModifiers.Control),shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if(e.KeyModifiers.HasFlag(KeyModifiers.Alt)||e.KeyModifiers.HasFlag(KeyModifiers.Meta))return false;
        if(e.Key==Key.Escape&&(copyPassages.Count>0||copyPreview.HasValue)){ClearCopyPassages();return true;}
        if(control&&shift&&e.Key==Key.C){_=CopyWholeDocumentAsync();return true;}
        if(!document)return false;
        if(control&&!shift&&e.Key==Key.C){_=CopySelectionAsync();return true;}
        if(control&&e.Key==Key.A)
        {
            copyPassages.Clear();copyPassages.Add(model.All);copyEdit=0;
            copyAnchor=model.All.Start;copyCaret=model.All.End;RefreshCopySelection();return true;
        }
        if(e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)||!shift&&copyCaret is null)return false;
        int current=copyCaret??DefaultCopyCaret();
        var p=model.ParagraphAt(current);
        bool forward=e.Key is Key.Right or Key.Down or Key.End;
        int target=e.Key switch
        {
            Key.Home=>control?model.All.Start:p.Start,
            Key.End=>control?model.All.End:p.End,
            Key.Up=>current>p.Start?p.Start:model.ParagraphAt(model.Step(current,false)).Start,
            Key.Down=>current<p.End?p.End:model.ParagraphAt(model.Step(current,true)).End,
            _ when control=>forward?model.WordAt(model.Step(current,true)).End:model.WordAt(model.Step(current,false)).Start,
            _=>model.Step(current,forward)
        };
        if(shift)
        {
            copyAnchor??=current;
            CommitCopyRange(CopyRange.Between(copyAnchor.Value,target));
        }
        else {copyPassages.Clear();copyEdit=-1;copyAnchor=target;}
        copyCaret=target;
        RefreshCopySelection();
        RevealCopyCaret(target);
        return true;
    }

    int DefaultCopyCaret()
    {
        if(IsSimplifiedReading&&ContinuousAnchor() is {} id&&copyModel?.ParagraphAt(id) is {} p)return p.Start;
        if(ShowsCalculatedPages&&composition is {} composed&&CopyPageCoordinates(composed.Pages[page]).FirstOrDefault() is {Range.Empty:false} first)
            return first.Range.Start;
        return 0;
    }

    void CommitCopyRange(CopyRange range)
    {
        if(copyEdit>=copyPassages.Count)copyEdit=-1;
        if(copyEdit>=0)
        {
            if(range.Empty){copyPassages.RemoveAt(copyEdit);copyEdit=-1;}
            else copyPassages[copyEdit]=range;
        }
        else if(!range.Empty){copyEdit=copyPassages.Count;copyPassages.Add(range);}
    }

    void RevealCopyCaret(int position)
    {
        if(ShowsCalculatedPages&&!IsSimplifiedReading&&composition is {} composed)
        {
            bool Contains(CopyRange r)=>position>=r.Start&&position<=r.End;
            if(CopyPageCoordinates(composed.Pages[page]).Any(c=>Contains(c.Range)))return;
            foreach(int n in Enumerable.Range(0,composed.Pages.Count).OrderBy(i=>Math.Abs(i-page)))
                if(CopyPageCoordinates(composed.Pages[n]).FirstOrDefault(c=>Contains(c.Range)) is {Range.Empty:false} target)
                {GoToPage(n);RevealPage(n,Math.Max(0,target.Rect.Top-36),target.Rect.Left);break;}
        }
        else if(copyModel?.ParagraphIdAt(position) is {} id&&documentIndex?.BodyIndices.TryGetValue(id,out int index)==true)
            readingList.ScrollIntoView(index);
    }
}
