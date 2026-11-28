using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace LecteurWord;

public sealed partial class ReaderWindow
{
    sealed record CopyPalette(Flyout Popup,Grid Commands,StackPanel Passages);
    CopyPalette? openCopyPalette;
    readonly TextBlock copyCount=new(){Name="DocumentSelectionCount",FontSize=11,VerticalAlignment=VerticalAlignment.Center};

    Control CreateCopyActions()
    {
        var anchor=IconButton("copy","Options de copie","Copy options",()=>Task.CompletedTask);
        anchor.Name="DocumentCopyPalette";
        var flyout=new Flyout{Placement=PlacementMode.BottomEdgeAlignedLeft};
        anchor.Flyout=flyout;
        flyout.Opening+=(_,_)=>BuildCopyPalette(flyout);
        flyout.Closed+=(_,_)=>{openCopyPalette=null;flyout.Content=null;};
        ReaderAppearance.Use(copyCount,TextBlock.ForegroundProperty,ReaderAppearance.Secondary);
        return new StackPanel{Name="DocumentCopyActions",Spacing=4,Orientation=Orientation.Horizontal,
            Children={anchor,copyCount}};
    }

    void BuildCopyPalette(Flyout flyout)
    {
        var commands=new Grid{Name="CopyPaletteCommands",ColumnDefinitions=new("*,*"),
            RowDefinitions=new("Auto,Auto,Auto,Auto"),ColumnSpacing=4,RowSpacing=4};
        var passages=new StackPanel{Name="CopyPalettePassages",Spacing=2,Margin=new Thickness(0,6,0,0)};
        var panel=new StackPanel{Name="CopyPalette",Width=296,Spacing=4,FlowDirection=FlowDirection};
        KeyboardNavigation.SetTabNavigation(panel,KeyboardNavigationMode.Cycle);
        panel.AddHandler(KeyDownEvent,(_,args)=>{if(HandleCopyPaletteKeys(args))args.Handled=true;},RoutingStrategies.Tunnel);
        ReaderAppearance.Use(panel,TextElement.ForegroundProperty,ReaderAppearance.Ink);

        var title=new TextBlock{Text=T("Options de copie","Copy options"),FontWeight=FontWeight.SemiBold,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0)};
        var close=new Button{Name="CopyPaletteClose",Content=Icons.Make("cancel"),Width=28,Height=27,Padding=new Thickness(4),
            HorizontalAlignment=HorizontalAlignment.Right,Classes={"reader-flat"}};
        LabelCopyControl(close,T("Fermer la palette de copie","Close copy palette"));
        close.Click+=(_,_)=>flyout.Hide();
        var header=new Grid{ColumnDefinitions=new("*,Auto"),Children={title,close}};
        Grid.SetColumn(close,1);
        panel.Children.Add(header);
        panel.Children.Add(commands);
        panel.Children.Add(new ScrollViewer{Content=passages,MaxHeight=Math.Clamp(Bounds.Height-350,90,180),
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        flyout.Content=panel;
        openCopyPalette=new(flyout,commands,passages);

        Add("All","copyAll","Copier tout le document","Copy entire document",CopyWholeDocumentAsync);
        Add("Selection","copyPassage","Copier la sélection","Copy selection",CopySelectionAsync);
        Add("Multiple","copyMultiple","Sélection multiple","Multiple selection",()=>
        {
            multipleCopy=!multipleCopy;
            FocusCopySurface();return Task.CompletedTask;
        });
        Add("Page","sheet","Copier la page courante","Copy current page",()=>CopyPagesAsync(CopyCurrentPage(),CopyCurrentPage()));
        Add("Range","copyRange","Copier une plage de pages","Copy a page range",ShowCopyPageRangeAsync);
        Add("Plain","copyPlain","Copier en texte brut","Copy as plain text",()=>CopyInFormatAsync(true));
        Add("Formatted","copyFormatted","Copier avec mise en forme","Copy with formatting",()=>CopyInFormatAsync(false));
        Add("Clear","copyClear","Effacer les sélections","Clear selections",()=>
        {
            ClearCopyPassages();return Task.CompletedTask;
        },closeAfter:false);
        UpdateCopyActions();

        void Add(string id,string icon,string fr,string en,Func<Task> action,bool closeAfter=true)
        {
            string name=T(fr,en);
            var label=new TextBlock{Text=name,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,FontSize=11};
            var glyph=Icons.Make(icon);
            glyph.VerticalAlignment=VerticalAlignment.Center;
            var tile=new Grid{ColumnDefinitions=new("24,*"),ColumnSpacing=3,Children={glyph,label}};
            Grid.SetColumn(label,1);
            var button=new Button{Name="CopyPalette"+id,Content=tile,MinHeight=43,Padding=new Thickness(6,5),
                HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Classes={"reader-flat"}};
            LabelCopyControl(button,name);
            button.Click+=async(_,_)=>{if(closeAfter)flyout.Hide();await action();};
            Grid.SetRow(button,commands.Children.Count/2);
            Grid.SetColumn(button,commands.Children.Count%2);
            commands.Children.Add(button);
        }
    }

    static void LabelCopyControl(Button button,string label)
    {
        AutomationProperties.SetName(button,label);
        ToolTip.SetTip(button,label);
        ToolTip.SetShowOnDisabled(button,true);
    }

    void UpdateCopyActions()
    {
        bool available=copyModel is not null&&!copyModel.All.Empty;
        int count=copyPassages.Count+(copyPreview is {Empty:false}&&copyEdit<0?1:0);
        copyCount.IsVisible=count>0;
        copyCount.Text=LocalCount("copy.passages",count,"{0:N0} passage sélectionné","{0:N0} passages sélectionnés",
            "{0:N0} passage selected","{0:N0} passages selected");
        if(openCopyPalette is not {} view)return;
        bool hasPages=available&&ShowsCalculatedPages&&composition?.Pages.Count>0;
        bool hasSelection=copyHighlights.Length>0;
        foreach(var command in view.Commands.Children.OfType<Button>())
        {
            command.IsEnabled=command.Name switch
            {
                "CopyPalettePage" or "CopyPaletteRange"=>hasPages,
                "CopyPaletteSelection" or "CopyPaletteClear"=>hasSelection,
                _=>available
            };
            if(command.Name=="CopyPaletteMultiple")
            {
                UpdateToggle(command,multipleCopy);
                AutomationProperties.SetItemStatus(command,multipleCopy?T("Sélectionné","Selected"):"");
            }
        }
        view.Passages.Children.Clear();
        view.Passages.IsVisible=copyPassages.Count>0;
        if(copyModel is not {} model)return;
        foreach(var (range,index) in copyPassages.Select((r,i)=>(r,i)).OrderBy(item=>item.r.Start))
        {
            string name=T("Désélectionner le passage","Deselect passage")+" "+(index+1).ToString("N0",uiCulture);
            var label=new TextBlock{Text=model.Excerpt(range),TextTrimming=TextTrimming.CharacterEllipsis,
                Margin=new Thickness(6,0),VerticalAlignment=VerticalAlignment.Center,FontSize=11};
            var button=new Button{Name="CopyPaletteRemovePassage",Content=Icons.Make("cancel"),
                Width=26,Height=25,Padding=new Thickness(4),Classes={"reader-flat"}};
            LabelCopyControl(button,name);
            button.Click+=(_,_)=>DeselectCopyPassage(index);
            var row=new Grid{ColumnDefinitions=new("*,Auto"),Children={label,button}};
            Grid.SetColumn(button,1);
            view.Passages.Children.Add(row);
        }
    }

    void DeselectCopyPassage(int index)
    {
        copyPassages.RemoveAt(index);
        copyEdit=-1;copyAnchor=copyCaret=null;
        RefreshCopySelection();
    }

    Task CopyInFormatAsync(bool plain)
    {
        plainCopy=plain;
        return copyHighlights.Length>0?CopySelectionAsync():CopyWholeDocumentAsync();
    }

    bool HandleCopyPaletteKeys(KeyEventArgs e)
    {
        if(openCopyPalette is not {Popup.IsOpen:true} view)return false;
        if(e.Key==Key.Escape){view.Popup.Hide();return true;}
        if(e.Key!=Key.C)return false;
        if(e.KeyModifiers==KeyModifiers.Control){_=CopySelectionAsync();return true;}
        if(e.KeyModifiers==(KeyModifiers.Control|KeyModifiers.Shift)){_=CopyWholeDocumentAsync();return true;}
        return false;
    }
}
