using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LecteurWord.Flow;

namespace LecteurWord;

public sealed partial class ReaderWindow
{
    sealed record CopyInlineSource(string Id,int Start);
    readonly record struct CopyInlineRange(int Visual,CopyRange Source);
    readonly ConditionalWeakTable<Inline,CopyInlineSource> copyInlineSources=new();
    readonly DispatcherTimer copyScroll=new(){Interval=TimeSpan.FromMilliseconds(28)};
    IPointer? copyPointer;
    Point copyDown,copyPoint;
    bool copyDragged;
    Action? copyClicked;

    void InitializeCopyInput()
    {
        viewport.Focusable=true;
        AddHandler(PointerMovedEvent,MoveCopyPointer,RoutingStrategies.Tunnel,handledEventsToo:true);
        AddHandler(PointerReleasedEvent,ReleaseCopyPointer,RoutingStrategies.Tunnel,handledEventsToo:true);
        PointerCaptureLost+=(_,e)=>{if(ReferenceEquals(e.Pointer,copyPointer))StopCopyDrag();};
        Closed+=(_,_)=>StopCopyDrag();
        copyScroll.Tick+=(_,_)=>ScrollCopyDrag();
    }

    void SetCopyInlineSource(Inline inline,string id,int start=0)=>copyInlineSources.Add(inline,new(id,start));

    void AttachCopyReadingText(CopyReadingText text)
    {
        if(copyModel is not {} model)return;
        var ranges=new List<CopyInlineRange>();
        int offset=0;
        Scan(text.Inlines!);
        text.Ranges=ranges.ToArray();
        if(text.Ranges.Length==0)return;
        text.Focusable=true;
        text.Cursor??=new Cursor(StandardCursorType.Ibeam);
        text.PointerPressed+=(_,e)=>
        {
            if(e.Source is Button || e.Source is Control disabled&&disabled.GetVisualAncestors()
                    .TakeWhile(parent=>!ReferenceEquals(parent,text)).Any(parent=>parent is Button))return;
            if(text.Hit(e.GetPosition(text)) is {} hit&&BeginCopyDrag(e,hit,text.FollowLink))text.Focus();
        };

        void Scan(InlineCollection nodes)
        {
            foreach(var node in nodes)
            {
                if(node is Span span){Scan(span.Inlines);continue;}
                int length=node is Run run?run.Text?.Length??0:1;
                if(copyInlineSources.TryGetValue(node,out var source)&&model.Source(source.Id,source.Start,source.Start+length) is {} mapped&&!mapped.Empty)
                    ranges.Add(new(offset,mapped));
                offset+=length;
            }
        }
    }

    sealed class CopyReadingText(ReaderWindow owner) : TextBlock
    {
        protected override Type StyleKeyOverride=>typeof(TextBlock);
        internal CopyInlineRange[] Ranges=[];
        internal Action? FollowLink;

        internal int? Hit(Point position)
        {
            if(Ranges.Length==0)return null;
            var layoutPoint=position-new Point(Padding.Left,Padding.Top);
            var hit=TextLayout.HitTestPoint(new Point(layoutPoint.X,layoutPoint.Y));
            int at=hit.CharacterHit.FirstCharacterIndex+hit.CharacterHit.TrailingLength;
            var segment=Ranges.MinBy(r=>Math.Max(0,Math.Max(r.Visual-at,at-(r.Visual+r.Source.End-r.Source.Start))));
            return owner.copyModel?.Snap(segment.Source.Start+Math.Clamp(at-segment.Visual,0,segment.Source.End-segment.Source.Start),
                hit.IsTrailing);
        }

        internal void PaintSelection(DrawingContext context)
        {
            if(owner.copyHighlights.Length==0)return;
            using var opacity=context.PushOpacity(.28);
            foreach(var segment in Ranges)
                foreach(var range in owner.CopyIntersections(segment.Source))
                    foreach(var rect in TextLayout.HitTestTextRange(segment.Visual+range.Start-segment.Source.Start,range.End-range.Start))
                        context.DrawRectangle(owner.ReadingAccent,null,new Rect(rect.X+Padding.Left,rect.Y+Padding.Top,rect.Width,rect.Height));
        }
    }

    sealed class CopyReadingTextOverlay(CopyReadingText text) : Control
    {
        public override void Render(DrawingContext context)=>text.PaintSelection(context);
    }

    sealed class CopyReadingTableOverlay(ReaderWindow owner,ComposedPage scene,double scale) : Control
    {
        public override void Render(DrawingContext context)
        {
            if(owner.copyHighlights.Length==0)return;
            using var opacity=context.PushOpacity(.28);
            foreach(var item in owner.CopyPageCoordinates(scene).Where(v=>owner.IsCopySelected(v.Range)))
            {
                var rect=item.Rect;
                context.DrawRectangle(owner.ReadingAccent,null,new Rect(rect.Left*scale,rect.Top*scale,rect.Width*scale,rect.Height*scale));
            }
        }
    }

    sealed class CopyReadingTable(ComposedPage scene,double scale) : Canvas
    {
        internal ComposedPage Scene=>scene;
        internal double Scale=>scale;
    }

    IEnumerable<CopyRange> CopyIntersections(CopyRange source)
    {
        int first=0,last=copyHighlights.Length;
        while(first<last)
        {
            int middle=(first+last)/2;
            if(copyHighlights[middle].End<=source.Start)first=middle+1;
            else last=middle;
        }
        for(int i=first;i<copyHighlights.Length&&copyHighlights[i].Start<source.End;i++)
            yield return new(Math.Max(source.Start,copyHighlights[i].Start),Math.Min(source.End,copyHighlights[i].End));
    }

    bool IsCopySelected(CopyRange source)=>CopyIntersections(source).Any();

    (CopyRange Range,PageRect Rect,bool Rtl)[] CopyPageCoordinates(ComposedPage scene)
    {
        if(copyModel is null)return [];
        if(!copyPageCoordinates.TryGetValue(scene,out var items))
        {
            items=scene.DisplayLines.SelectMany(CopyLineCoordinates).ToArray();
            copyPageCoordinates.Add(scene,items);
        }
        return items;
    }

    IEnumerable<(CopyRange Range,PageRect Rect,bool Rtl)> CopyLineCoordinates(PageLine line)
    {
        if(copyModel is not {} model)yield break;
        if(line.Native is null)
        {
            // The historical single-page profile carries source runs without shaped clusters.
            foreach(var f in line.Fragments.Where(f=>!f.Generated))
            {
                if(model.Source(f.RunId,f.Offset,f.Offset+f.Text.Length) is not {Empty:false} range)continue;
                var width=Math.Max(1,f.Text.Length*f.Style.Size*.49f);
                foreach(var item in Divide(range,new(f.X,line.Baseline-line.Height*.8f,width,line.Height),false))
                    yield return item;
            }
            yield break;
        }
        foreach(var cluster in PageCoordinates.Clusters(line))
        {
            var ranges=DocumentCopyModel.Union(cluster.Sources.Select(model.Source).OfType<CopyRange>());
            foreach(var range in ranges)
                foreach(var item in Divide(range,cluster.Rect,cluster.RightToLeft))
                    yield return item;
        }
        foreach(var tab in line.Tabs)
            if(model.Source(tab.RunId,0,1) is {Empty:false} range&&tab.To>tab.From)
                yield return (range,new(tab.From,line.NativeTop,tab.To-tab.From,line.Height),line.Native.Properties.RightToLeft);

        IEnumerable<(CopyRange,PageRect,bool)> Divide(CopyRange range,PageRect box,bool rtl)
        {
            int start=model.Snap(range.Start),end=model.Snap(range.End,true);
            if(start==end)yield break;
            var boundaries=new List<int>{start};
            while(boundaries[^1]<end)boundaries.Add(model.Step(boundaries[^1],true));
            float width=box.Width/(boundaries.Count-1);
            for(int i=0;i<boundaries.Count-1;i++)
                yield return (new(boundaries[i],boundaries[i+1]),box with
                {Left=box.Left+(rtl?boundaries.Count-2-i:i)*width,Width=width},rtl);
        }
    }

    int? HitCopyPage(ComposedPage scene,Point point,bool nearest)
    {
        static double Distance(double position,double start,double end)=>Math.Max(0,Math.Max(start-position,position-end));
        var items=CopyPageCoordinates(scene);
        if(items.Length==0)return null;
        var best=items.MinBy(c=>Distance(point.Y,c.Rect.Top,c.Rect.Top+c.Rect.Height)*15+
            Distance(point.X,c.Rect.Left,c.Rect.Left+c.Rect.Width));
        if(!nearest&&!best.Rect.Contains(point.X,point.Y))return null;
        bool second=point.X>=best.Rect.Left+best.Rect.Width/2;
        return second!=best.Rtl?best.Range.End:best.Range.Start;
    }

    bool BeginCopyDrag(PointerPressedEventArgs e,int position,Action? clicked=null)
    {
        if(copyModel is not {} model||!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed||e.Pointer.Type==PointerType.Touch)
            return false;
        if(copyPointer is not null)StopCopyDrag();
        bool extend=e.KeyModifiers.HasFlag(KeyModifiers.Shift)&&copyAnchor.HasValue;
        bool add=multipleCopy||e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if(!extend)
        {
            if(!add)copyPassages.Clear();
            copyAnchor=position;copyEdit=-1;
        }
        copyCaret=position;
        copyPreview=CopyRange.Between(copyAnchor!.Value,position);
        if(e.ClickCount>=2&&!extend)
        {
            copyPreview=e.ClickCount>=3?model.ParagraphAt(position):model.WordAt(position);
            copyAnchor=copyPreview.Value.Start;copyCaret=copyPreview.Value.End;
        }
        copyDown=copyPoint=e.GetPosition(this);copyDragged=extend||e.ClickCount>=2;copyClicked=clicked;
        copyPointer=e.Pointer;e.Pointer.Capture(this);
        e.Handled=true;
        RefreshCopySelection();
        return true;
    }

    void MoveCopyPointer(object? sender,PointerEventArgs e)
    {
        if(!ReferenceEquals(copyPointer,e.Pointer))return;
        copyPoint=e.GetPosition(this);
        copyDragged|=Math.Abs(copyPoint.X-copyDown.X)>3||Math.Abs(copyPoint.Y-copyDown.Y)>3;
        if(copyDragged)
        {
            ExtendCopyPointer();
            if(!copyScroll.IsEnabled)copyScroll.Start();
        }
        e.Handled=true;
    }

    void ReleaseCopyPointer(object? sender,PointerReleasedEventArgs e)
    {
        if(!ReferenceEquals(copyPointer,e.Pointer)||e.InitialPressMouseButton!=MouseButton.Left)return;
        var click=copyDragged?null:copyClicked;
        if(copyPreview is {} draft&&copyDragged)CommitCopyRange(draft);
        StopCopyDrag();copyPreview=null;
        RefreshCopySelection();
        e.Handled=true;
        click?.Invoke();
    }

    void StopCopyDrag()
    {
        var pointer=copyPointer;copyPointer=null;copyClicked=null;
        copyScroll.Stop();
        if(pointer?.Captured==this)pointer.Capture(null);
        copyPreview=null;
    }

    void ExtendCopyPointer()
    {
        if(copyAnchor is not int anchor||HitCopySurface(copyPoint) is not int hit||hit==copyCaret)return;
        copyCaret=hit;copyPreview=CopyRange.Between(anchor,hit);
        RefreshCopySelection();
    }

    int? HitCopySurface(Point point)
    {
        if(!IsSimplifiedReading&&composition is {} composed)
        {
            if(pageVisuals.Count==0)return null;
            var nearest=pageVisuals.Select(p=>(Index:p.Key,Image:p.Value.Paper,Rect:BoundsInWindow(p.Value.Paper)))
                .MinBy(item=>DistanceTo(item.Rect,point));
            var local=this.TranslatePoint(point,nearest.Image);
            return local is {} position?HitCopyPage(composed.Pages[nearest.Index],
                new(position.X/(PointsToDip*zoom),position.Y/(PointsToDip*zoom)),true):null;
        }
        var region=notePane.IsVisible&&BoundsInWindow(notePane).Contains(point)?(Control)notePane:readingList;
        var target=region.GetVisualDescendants().OfType<Control>()
            .Where(c=>c is CopyReadingText {Ranges.Length:>0} or CopyReadingTable)
            .Where(c=>c.IsVisible&&BoundsInWindow(c).Intersects(BoundsInWindow(region)))
            .MinBy(c=>DistanceTo(BoundsInWindow(c),point));
        if(target is null||this.TranslatePoint(point,target) is not {} offset)return null;
        if(target is CopyReadingText text)return text.Hit(offset);
        var table=(CopyReadingTable)target;
        return HitCopyPage(table.Scene,new(offset.X/table.Scale,offset.Y/table.Scale),true);
    }

    Rect BoundsInWindow(Control control)=>new(control.TranslatePoint(new Point(),this)??new Point(),control.Bounds.Size);
    static double DistanceTo(Rect bounds,Point point)=>
        Math.Max(0,Math.Max(bounds.Top-point.Y,point.Y-bounds.Bottom))*5+
        Math.Max(0,Math.Max(bounds.Left-point.X,point.X-bounds.Right));

    void ScrollCopyDrag()
    {
        if(copyPointer is null){copyScroll.Stop();return;}
        var scroll=IsSimplifiedReading?ReadingScroller():viewport;
        if(scroll is null)return;
        var bounds=BoundsInWindow(scroll);
        if(copyPoint.X<bounds.Left-40||copyPoint.X>bounds.Right+40)return;
        double step=copyPoint.Y<bounds.Top+25?-Math.Clamp(bounds.Top+25-copyPoint.Y,0,58):
            Math.Clamp(copyPoint.Y-bounds.Bottom+25,0,58);
        if(step==0)return;
        scroll.Offset=new Vector(scroll.Offset.X,Math.Clamp(scroll.Offset.Y+step,0,Math.Max(0,scroll.Extent.Height-scroll.Viewport.Height)));
        ExtendCopyPointer();
    }
}
