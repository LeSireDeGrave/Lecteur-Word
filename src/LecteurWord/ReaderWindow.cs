using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Platform;
using Avalonia.Styling;
using LecteurWord.DocxCore;
using LecteurWord.Flow;
using LecteurWord.Platform;

namespace LecteurWord;
public sealed partial class ReaderWindow:Window
{
    readonly Grid body=new(){ColumnDefinitions=new ColumnDefinitions("220,5,*,0,0")};
    readonly StackPanel navigation=new(){Spacing=8,Margin=new Thickness(16)};
    readonly StackPanel navItems=new(){Spacing=6};
    readonly Border sidebar=new(),stage=new(),header=new(),toolbarBorder=new(),footer=new();
    readonly TextBlock fileLabel=new(){Text="Lecteur Word",FontSize=12,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly TextBlock status=new(){FontSize=12,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock buildLabel=new(){FontSize=11,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=142,Name="BuildReference"};
    readonly TextBlock copyConfirmation=new(){FontSize=11,VerticalAlignment=VerticalAlignment.Center,IsVisible=false,Name="CopyConfirmation"};
    readonly Avalonia.Threading.DispatcherTimer copyTimer=new(){Interval=TimeSpan.FromSeconds(3)};
    readonly TextBlock pageLabel=new(){Name="PageStatus",VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock warning=new(){Name="ReadingBanner",TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(16,8)};
    readonly TextBox query=new(){PlaceholderText="Rechercher / Search",Name="SearchBox"};
    readonly ScrollViewer viewport=new(){Name="PageViewport",HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly TextBlock empty=new(){Name="ReadingAvailability",FontSize=20,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
    readonly Button openReading=new(){Name="OpenContinuousReading",HorizontalAlignment=HorizontalAlignment.Center};
    readonly Button openDiagnostics=new(){Name="OpenPaginationDiagnostics",HorizontalAlignment=HorizontalAlignment.Center};
    readonly Button docPageDiagnostics=new(){Name="DocPageReservations",IsVisible=false,VerticalAlignment=VerticalAlignment.Center};
    readonly StackPanel unavailablePanel=new(){Spacing=14,HorizontalAlignment=HorizontalAlignment.Center,
        VerticalAlignment=VerticalAlignment.Center,MaxWidth=490,Margin=new Thickness(18)};
    readonly Button previous,next,export,zoomOut,zoomIn,diagnostics,cancel,fitWidth;
    bool fittingWidth;
    readonly Control[] sizeDependentControls;
    readonly SemaphoreSlim loader=new(1,1);
    static readonly InspectionOptions OpenInspectionOptions=new();
    static long nextOpenRequest;
    readonly List<(Button Button,string Fr,string En)> labels=[];
    readonly List<Bitmap> thumbnails=[];
    CancellationTokenSource? pending,exportCancellation;
    InspectionResult? inspection;FlowDocument? flow;Composition? composition;
    PageCompositionLease? nativePageLease;
    internal string? NativePageStatus {get;private set;}
    IReadOnlyList<PagePlacementGap> nativePageGaps=[];
    int page;double zoom=1;bool english,navVisible=true,closed;
    readonly ThemePreference? themePreference;
    readonly ReaderAppearance appearance;
    readonly Button chocolateTheme,blueTheme,nightTheme,systemTheme,lightTheme;
    string navMode="pages",fileName="";
    public InspectionResult? Inspection=>inspection;
    public Composition? CurrentComposition=>composition;
    public int CurrentPage=>composition?.Available==true&&!simplified?page+1:0;
    public double Zoom=>IsSimplifiedReading?readingZoom:zoom;
    public string Language=>uiCulture.Name;
    public bool NavigationVisible=>navVisible;
    public bool ExportAvailable(ExportFormat format)
    {
        if(inspection is null||nativePageLease is not {} lease)return false;
        try{return Publications.Prepare(new(inspection,lease.Snapshot,fileName),new(format),default).Allowed;}
        catch(InvalidDataException){return false;}
    }
    string T(string fr,string en)=>Translate(fr,en);
    public ReaderWindow():this(null){}

    internal ReaderWindow(ThemePreference? preference, SessionRecoveryService? recovery = null, string? startupWarning = null,
        ExtensionManagerService? extensions = null, Func<FilePickerOpenOptions, Task<IReadOnlyList<IStorageFile>>>? wordPicker = null)
    {
        themePreference=preference;this.recovery=recovery;this.startupWarning=startupWarning;this.extensions=extensions;
        this.wordPicker=wordPicker;
        appearance=ReaderAppearance.Current;
        LoadLanguage();
        LoadAccessibility();
        LoadReadingColor();
        if(preference is not null)historicalFontPreferences=new(Path.Combine(preference.DirectoryPath,"historical-fonts.json"));
        Title="Lecteur Word";Icon=BrandAssets.WindowIcon;Width=1240;Height=850;MinWidth=640;MinHeight=500;
        FontFamily=new FontFamily("avares://Avalonia.Fonts.Inter/Assets#Inter");FontSize=13;
        var root=new Grid{RowDefinitions=new RowDefinitions("43,Auto,*,Auto")};Content=root;
        var open=IconButton("open","Ouvrir un document Word (Ctrl+O)","Open a Word document (Ctrl+O)",ChooseOpen);
        var properties=IconButton("info","Propriétés du document","Document properties",()=>{ShowPanel("properties");return Task.CompletedTask;});
        properties.Name="DocumentProperties";
        export=IconButton("export","Exporter","Export",ShowPublicationAsync);
        export.Name="OpenPublication";UpdateToggle(export,true);
        closeWordDocument=IconButton("cancel","Fermer le document (Ctrl+W)","Close document (Ctrl+W)",
            ()=>{CloseWordDocument();return Task.CompletedTask;});
        closeWordDocument.Name="CloseWordDocument";
        AddGroup(open,closeWordDocument,properties,export);

        var outline=IconButton("nav","Sommaire","Outline",()=>{ShowPanel("outline");return Task.CompletedTask;});
        var find=IconButton("search","Rechercher (Ctrl+F)","Search (Ctrl+F)",()=>{ShowPanel("search");query.Focus();return Task.CompletedTask;});
        var bookmarks=IconButton("bookmark","Signets du document","Document bookmarks",()=>{ShowPanel("bookmarks");return Task.CompletedTask;});
        previous=IconButton("prev","Page précédente (Alt+←)","Previous page (Alt+←)",()=>{GoToPage(page-1);return Task.CompletedTask;});
        next=IconButton("next","Page suivante (Alt+→)","Next page (Alt+→)",()=>{GoToPage(page+1);return Task.CompletedTask;});
        pageActions.Children.Add(previous);pageActions.Children.Add(next);
        InitializePageNumberInput();
        AddGroup(outline,find,bookmarks,CreateCopyActions(),pageActions);

        rulerToggle=IconButton("ruler","Afficher ou masquer la règle (F7)","Toggle ruler (F7)",()=>{ToggleRuler();return Task.CompletedTask;});rulerToggle.Name="ToggleRuler";
        marksToggle=IconButton("marks","Afficher ou masquer les marques de mise en forme","Toggle formatting marks",()=>{ToggleMarks();return Task.CompletedTask;});marksToggle.Name="ToggleNonprinting";
        var fitPage=IconButton("fit","Ajuster à la largeur (Ctrl+9)","Fit to width (Ctrl+9)",()=>{FitToWidth();return Task.CompletedTask;});fitPage.Name="TopFitWidth";
        var fitSheet=IconButton("sheet","Ajuster à la page","Fit to page",()=>{FitToPage();return Task.CompletedTask;});
        fitSheet.Name="TopFitPage";
        chocolateTheme=IconButton("sun","Chocolat & Crème","Chocolate & Cream",()=>{SetTheme(1);return Task.CompletedTask;});
        blueTheme=IconButton("palette","Bleu Microsoft","Microsoft Blue",()=>{SetTheme(2);return Task.CompletedTask;});
        nightTheme=IconButton("moon","Sombre","Dark",()=>{SetTheme(3);return Task.CompletedTask;});
        systemTheme=IconButton("system","Système","System",()=>{SetTheme(0);return Task.CompletedTask;});
        lightTheme=IconButton("daylight","Clair","Light",()=>{SetTheme(4);return Task.CompletedTask;});
        lightTheme.Name="ThemeLight";
        chocolateTheme.Name="ThemeChocolate";blueTheme.Name="ThemeMicrosoftBlue";
        nightTheme.Name="ThemeNight";systemTheme.Name="ThemeSystem";
        InitializeViewButtons();
        AddGroup(rulerToggle,marksToggle,fitPage,lightTheme,chocolateTheme,blueTheme,nightTheme,systemTheme,ReadingColorButton());
        AddGroup(fitSheet);

        navigationToggle=IconButton("sidebar","Afficher ou masquer la navigation (F9)","Toggle navigation (F9)",()=>{ToggleNavigation();return Task.CompletedTask;});navigationToggle.Name="ToggleNavigation";
        panelToggle=IconButton("drawer","Afficher ou masquer les éléments (F8)","Toggle document elements (F8)",()=>{ToggleElements();return Task.CompletedTask;});panelToggle.Name="ToggleElements";
        cancel=IconButton("cancel","Annuler l’opération","Cancel operation",()=>{pending?.Cancel();exportCancellation?.Cancel();return Task.CompletedTask;});cancel.IsVisible=false;
        AddGroup(navigationToggle,panelToggle,cancel);

        zoomOut=IconButton("minus","Réduire (Ctrl+-)","Zoom out (Ctrl+-)",()=>{SetZoom(Zoom-.1);return Task.CompletedTask;});
        zoomIn=IconButton("plus","Agrandir (Ctrl++)","Zoom in (Ctrl++)",()=>{SetZoom(Zoom+.1);return Task.CompletedTask;});
        fitWidth=IconButton("fit","Ajuster à la largeur (Ctrl+9)","Fit to width (Ctrl+9)",()=>{FitToWidth();return Task.CompletedTask;});
        var copyBuild=IconButton("copy","Copier la référence du build","Copy build reference",CopyBuildReferenceAsync);copyBuild.Name="CopyBuildReference";
        diagnostics=IconButton("info","À propos de Lecteur Word","About Lecteur Word",
            async()=>await TrackDialog(new AboutWindow(() => english,T)).ShowDialog(this));diagnostics.Name="AboutLecteurWord";
        var footerProperties=IconButton("properties","Propriétés du document","Document properties",()=>{ShowPanel("properties");return Task.CompletedTask;});
        footerProperties.Name="FooterDocumentProperties";

        InitializePlatformButtons();
        tools.Children.Add(navigationExtensionsToolbar);
        InitializeWorkspace(root);InitializeFooter(root,footerProperties,copyBuild);
        DragDrop.SetAllowDrop(root,true);
        DragDrop.AddDragOverHandler(root,(_,args)=>
        {
            args.DragEffects=DroppedDocument(args) is null?DragDropEffects.None:DragDropEffects.Copy;
            args.Handled=true;
        });
        DragDrop.AddDropHandler(root,async (_,args)=>
        {
            args.Handled=true;
            if(DroppedDocument(args) is {} path)await OpenDocumentAsync(path);
        });
        openReading.Click+=(_,_)=>SetReadingView(ReadingView.Continuous);
        openDiagnostics.Click+=(_,_)=>ShowPanel("diagnostics");
        docPageDiagnostics.Click+=(_,_)=>ShowPanel("diagnostics");
        sizeDependentControls=[fitPage,fitSheet];
        copyTimer.Tick+=(_,_)=>{copyConfirmation.IsVisible=false;copyTimer.Stop();};
        query.TextChanged+=(_,_)=>{if(navMode=="search")FillSearch();};
        viewport.SizeChanged+=(_,_)=>{if(CurrentPage>0){if(fittingWidth)FitToWidth();else if(fittingPage)FitToPage();}UpdateRuler();};
        AddHandler(KeyDownEvent,OnWorkspaceKeys,RoutingStrategies.Tunnel);
        InitializeCopyInput();
        KeyDown+=OnKeys;Closed+=(_,_)=>{closed=true;copyTimer.Stop();typographyCancellation?.Cancel();pending?.Cancel();exportCancellation?.Cancel();ResetPageDeck();nativePageLease?.Dispose();foreach(var thumb in thumbnails)thumb.Dispose();};
        appearance.Changed+=UpdateThemeIndicators;
        Closed+=(_,_)=>appearance.Changed-=UpdateThemeIndicators;
        appearance.Configure(themePreference,HighContrast);
        UpdateThemeIndicators();
        ApplyInterfaceScale();UpdateUi();FillPanel();
        InitializeRecovery();
    }
    public async Task CopyBuildReferenceAsync()
    {
        if(Clipboard is not {} clipboard){status.Text=T("Presse-papiers indisponible","Clipboard unavailable");return;}
        try
        {
            await clipboard.SetTextAsync(BuildReference.Current.FullReference(english));
            copyConfirmation.Text=T("Référence copiée","Reference copied");copyConfirmation.IsVisible=true;copyTimer.Stop();copyTimer.Start();
        }
        catch(Exception){status.Text=T("Copie indisponible","Copy unavailable");}
    }
    Button IconButton(string icon,string fr,string en,Func<Task> action)
    {
        var b=new Button{Content=Icons.Make(icon),Width=32,Height=31,Padding=new Thickness(6),CornerRadius=new CornerRadius(5),Classes={"reader-flat"},Name="Action_"+icon+"_"+labels.Count};
        labels.Add((b,fr,en));ToolTip.SetTip(b,T(fr,en));AutomationProperties.SetName(b,T(fr,en));
        b.Click+=async(_,_)=>{try{await action();}catch(Exception error){RecordIncident(error,SessionStage.Interface);status.Text=T("Action interrompue — consulter le rapport","Action interrupted — view incident report");}};return b;
    }
    async Task ChooseOpen()
    {
        if (filePickerOpen) return;
        filePickerOpen=true;
        try
        {
            var options=WordPickerOptions();
            var files=await (wordPicker is null?StorageProvider.OpenFilePickerAsync(options):wordPicker(options));
            try
            {
                if(!closed && files.Count>0 && files[0].TryGetLocalPath() is {} path)await OpenDocumentAsync(path);
            }
            finally { foreach (var file in files) file.Dispose(); }
        }
        catch(Exception error)
        {
            RecordIncident(error,SessionStage.Interface);
            status.Text=T("Action interrompue - consulter le rapport","Action interrupted - view incident report");
        }
        finally { filePickerOpen=false; }
    }

    static string? DroppedDocument(DragEventArgs args)
    {
        if(args.DataTransfer.TryGetFiles() is not [IStorageFile file] || file.TryGetLocalPath() is not {} path)
            return null;
        return Path.IsPathFullyQualified(path)&&AcceptsWordExtension(path)
            ? path : null;
    }

    public Task OpenDocumentAsync(string path) => OpenDocumentAsync(path, null);

    async Task OpenDocumentAsync(string path, ReadingSnapshot? restore)
    {
        try { path=Path.GetFullPath(path); }
        catch (ArgumentException error)
        {
            RecordIncident(error,SessionStage.OpenDocument);
            status.Text=T("Chemin du document invalide","Invalid document path");
            return;
        }
        if(recovery?.BlockedDocument==path && restore is not null)return;
        if(recovery?.BlockedDocument==path && !await ConfirmBlockedOpenAsync())return;
        long request=Interlocked.Increment(ref nextOpenRequest);
        var open=System.Diagnostics.Stopwatch.StartNew();
        Log("queued","");
        typographyCancellation?.Cancel();pending?.Cancel();var cancellation=new CancellationTokenSource();pending=cancellation;cancel.IsVisible=true;
        if (wordHome is not null) wordHome.IsEnabled=false;
        PageCompositionLease? candidate=null;
        status.Text=T("Lecture et inspection…","Reading and inspecting…");
        bool published=false;
        var operation=new SessionOperation(restore is null?SessionStage.OpenDocument:SessionStage.RestoreDocument,path);
        activeDocumentOperation=operation;
        TryRecovery(service=>service.Begin(operation,retry:restore is not null&&service.Start.Interrupted));
        try
        {
            await loader.WaitAsync(cancellation.Token);
            Log("worker","acquired");
            try
            {
                var data=await Task.Run(()=>
                {
                    ReaderOpenMemory.Prepare(OpenInspectionOptions,request,cancellation.Token);
                    var clock=new OpenClock();
                    var result=DocumentInspector.InspectReaderDocument(path,OpenInspectionOptions,cancellation.Token);
                    bool importedDoc=result.Manifest.Format=="legacyDoc";
                    clock.Report(request,"inspection",result.Manifest.InspectionComplete?"ready":
                        result.Manifest.Diagnostics.FirstOrDefault(d=>d.Severity=="error")?.Code??"unavailable");
                    var model=FlowReader.Read(result);
                    var reading=ReadableReader.Read(result,cancellation.Token,out var preparedModel,request);
                    bool hasTables=reading.Available&&reading.Presentation.BodyBlocks.Any(b=>b.Kind=="table");
                    clock=new OpenClock();
                    if(reading.Available)candidate=PageComposer.Compose(result,cancellation.Token,hasTables,preparedModel,
                        ReadHistoricalChoices(result.Manifest.SourceSha256));
                    var proposed=candidate?.Snapshot;
                    clock.Report(request,"composition",proposed?.Coverage.ToString()??"skipped");
                    bool adopt=CanShowNativePages(proposed,importedDoc);
                    var pageModel=adopt?proposed!.RulerModel!:LayoutReader.Read(result,cancellation.Token);
                    var layout=adopt
                        ?proposed!.Rendering.Pagination==PageCoverage.Partial
                            ?proposed.Composition with{DisplayMeasuredPrefix=true}:proposed.Composition
                        :LegacySinglePage.TryCompose(proposed,pageModel,cancellation.Token)??
                            (proposed is null?new Composition([],model.Issues):proposed.Composition with{Pages=[]});
                    var readingLayout=pageModel.Paragraphs.ToDictionary(p=>p.Id,StringComparer.Ordinal);
                    if(proposed?.RulerModel is {} nativeLayout)
                        foreach(var p in nativeLayout.Paragraphs)readingLayout.TryAdd(p.Id,p);
                    var index=ReaderDocumentIndex.Build(result,reading,layout,cancellation.Token,proposed?.Semantic);
                    var copy=DocumentCopyModel.Build(reading,index,readingLayout,cancellation.Token);
                    return(result,model,layout,pageModel,reading,readingLayout,index,copy,importedDoc,nativeStatus:proposed?.Coverage.ToString(),
                        gaps:proposed?.Gaps??[]);
                },cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if(closed||pending!=cancellation)return;
                readingList.ItemsSource=null;foreach(var image in readingImages.Values)image.Dispose();readingImages.Clear();readingImagePixels=0;
                ResetPageDeck();
                nativePageLease?.Dispose();nativePageLease=candidate;candidate=null;
                NativePageStatus=data.nativeStatus;SetNativeSelection(0,[]);
                nativePageGaps=data.gaps;
                displayedFonts=null;inspection=data.result;flow=data.model;composition=data.layout;pageModel=data.layout.Available?data.pageModel:null;
                readable=data.reading;readingParagraphs=data.readingLayout;typographyDiagnostics=null;documentIndex=data.index;fileName=Path.GetFileName(path);
                ResetDocumentCopy(data.copy);
                page=0;collapsedOutline.Clear();visibleBlockId=null;CurrentBlockId=null;CurrentNoteReferenceId=null;CurrentSection=1;ActiveReadingContext=null;
                readingView=data.layout.Available?ReadingView.SinglePage:
                    data.importedDoc&&readable.Available?ReadingView.Continuous:ReadingView.Unavailable;
                fittingWidth=fittingPage=false;
                readingList.ItemsSource=readable.Presentation.BodyBlocks;
                PreparePageAids();SelectPageParagraph();RefreshReadingAppearance();RefreshElements(reset:true);UpdateUi();
                if(CurrentPage>0)RevealPage(page);
                if(data.importedDoc&&IsSimplifiedReading)ResetReadingPosition();
                if(restore is not null)ApplyReadingSnapshot(restore);
                activeDocumentPath=path;
                resumeCandidate=null;
                published=true;
                Log("publication",NativePageStatus??"unavailable");
            }
            finally{loader.Release();}
        }
        catch(OperationCanceledException)
        {
            Log("finished",pending==cancellation?"cancelled":"superseded");
            if(pending==cancellation&&!closed){UpdateUi();status.Text=T("Lecture annulée ; document précédent conservé","Inspection cancelled; previous document retained");}
        }
        catch(Exception error)
        {
            Log("exception",error.GetType().Name);
            RecordIncident(error,operation.Stage);
            if(pending==cancellation&&!closed)status.Text=T("Rendu interrompu — contenu hors limites","Rendering stopped — resource or format limit");
        }
        finally
        {
            candidate?.Dispose();cancellation.Dispose();
            if(pending==cancellation)
            {
                pending=null;activeDocumentOperation=null;
                if (wordHome is not null) wordHome.IsEnabled=true;
                if(!closed)SaveReading(completed:true, successfulDocument:published?path:null);
            }
            cancel.IsVisible=pending is not null||exportCancellation is not null;
        }

        void Log(string phase,string outcome)=>OpenTrace.Log.Phase(request,phase,outcome,open.Elapsed.TotalMilliseconds,-1);
    }
    public void GoToPage(int index)
    {
        if(!ShowsCalculatedPages||simplified)return;
        var before=restoringPosition?null:CapturePosition();
        ActivatePage(Math.Clamp(index,0,composition!.Pages.Count-1));
        if(fittingWidth)FitToWidth();
        else if(fittingPage)FitToPage();
        RevealPage(page);
        UpdateActions();UpdateNavigationPosition();if(navMode=="pages")FillPanel();
        RememberNavigation(before);
    }
    public void SetZoom(double value)
    {
        if(IsSimplifiedReading)
        {
            string? anchor=ContinuousAnchor();
            readingZoom=Math.Clamp(value,.8,1.7);SetReadingTemplate();UpdateFacts(false);
            if(anchor is not null&&documentIndex?.BodyIndices.TryGetValue(anchor,out int index)==true)
                MoveReadingBlock(index,alignAtTop:false);
            return;
        }
        fittingWidth=fittingPage=false;ApplyPageZoom(value);
    }
    void ApplyPageZoom(double value)
    {
        double y=PageOffsetInPoints();
        zoom=Math.Clamp(value,.3,2);
        if(CurrentPage==0)return;
        RevealPage(page,y);
        UpdateFacts(true);UpdateRuler();
    }
    public void FitToWidth()
    {
        if(CurrentPage==0)return;
        double width=viewport.Viewport.Width>0?viewport.Viewport.Width:viewport.Bounds.Width;
        if(width<=0)return;
        double inset=2*PageInset+3+(readingView==ReadingView.FacingPages?SpreadGutter:0);
        fittingPage=false;fittingWidth=true;ApplyPageZoom(Math.Max(1,width-inset)/(PageWidthInPoints(page)*PointsToDip));
    }
    public void ToggleNavigation()
    {
        if(navVisible&&!sidebar.IsVisible)preferElements=false;
        else {navVisible=!navVisible;if(navVisible)preferElements=false;}
        UpdatePanels();
    }
    public void SetTheme(int value)
    {
        if(activeTheme is {} extension && extensions is not null)
        {
            try { extensions.SetEnabled(extension.Manifest.Id,false); }
            catch (Exception error) { RecordIncident(error,SessionStage.ApplyExtension,extension.Manifest.Identity); return; }
            activeTheme=null;
        }
        var choice=Enum.IsDefined((ReaderTheme)value)?(ReaderTheme)value:ReaderTheme.System;
        appearance.Set(choice,null,HighContrast);
        if(themePreference?.Save(choice)==false)
            status.Text=T("Thème appliqué · préférence non enregistrée","Theme applied · preference could not be saved");
    }

    void ApplyTheme()
    {
        ThemeColors? colors=activeTheme?.Package.Theme is {} palette
            ? activeTheme.Settings.AlternateTheme ? palette.Alternate : palette.Default
            : null;
        appearance.Set(appearance.Choice,colors,HighContrast);
    }

    readonly HashSet<Window> readerDialogs=[];

    T TrackDialog<T>(T window) where T:Window
    {
        window.FlowDirection=FlowDirection;
        readerDialogs.Add(window);
        window.Closed+=(_,_)=>readerDialogs.Remove(window);
        window.Opened+=(_,_)=>ScaleWindow(window);
        return window;
    }

    void UpdateThemeIndicators()
    {
        UpdateThemeSelection();
        UpdateRuler();
        InvalidateReadingPageColors();
        string? anchor=IsSimplifiedReading?ContinuousAnchor():null;
        var offset=IsSimplifiedReading?ReadingScroller()?.Offset:null;
        RefreshReadingAppearance();
        if(anchor is not null&&documentIndex?.BodyIndices.TryGetValue(anchor,out int index)==true)
        {
            MoveReadingBlock(index,alignAtTop:true);
            if(offset is {} saved && ReadingScroller() is {} scroll)scroll.Offset=saved;
        }
        if(navMode=="search")FillSearch();
    }

    void UpdateThemeSelection()
    {
        foreach(var (action,choice) in new[]{
            (lightTheme,ReaderTheme.Light),(chocolateTheme,ReaderTheme.Chocolate),(blueTheme,ReaderTheme.MicrosoftBlue),
            (nightTheme,ReaderTheme.Night),(systemTheme,ReaderTheme.System)})
        {
            bool selected=!appearance.CommunityActive&&appearance.Choice==choice;
            UpdateToggle(action,selected);
            AutomationProperties.SetItemStatus(action,selected?T("Sélectionné","Selected"):"");
        }
    }
    void UpdateUi()
    {
        buildLabel.Text=BuildReference.Current.CompactReference(english);ToolTip.SetTip(buildLabel,BuildReference.Current.FullReference(english));
        if(copyConfirmation.IsVisible)copyConfirmation.Text=T("Référence copiée","Reference copied");
        fileLabel.Text=fileName;ToolTip.SetTip(fileLabel,fileName.Length==0?null:fileName);
        Title=fileName.Length==0?"Lecteur Word":fileName+" — Lecteur Word";
        bool available=composition?.Available==true;
        UpdateReadingMode();
        UpdateWordHome();
        unavailablePanel.IsVisible=readingView==ReadingView.Unavailable&&wordHome?.IsVisible!=true;
        openDiagnostics.IsVisible=inspection is not null;
        openDiagnostics.Content=T("Voir les diagnostics","View diagnostics");
        openReading.IsVisible=CanUseView(ReadingView.Continuous);
        openReading.Content=T("Ouvrir en lecture continue","Open in continuous reading");
        empty.Text=inspection is null?T("Ouvrir un document Word","Open a Word document"):
            !inspection.Manifest.InspectionComplete?WordOpenFailure():
            T("Ce document ne peut pas encore être paginé entièrement. Les diagnostics indiquent les éléments en cause.",
                "This document cannot yet be fully paginated. The diagnostics identify what prevents pagination.");
        warning.Text=inspection is null||readingView==ReadingView.Unavailable?"":
            available&&HasDocPageReservations?
                nativePageLease?.Snapshot.Rendering.Pagination==PageCoverage.Partial
                    ?LocalFormat("pages.doc-partial","{0} pages calculées · pagination partielle",
                        "{0} composed pages · partial pagination",composition!.Pages.Count)
                    :LocalFormat("pages.doc-reserved","{0} pages calculées · réserves de restitution",
                        "{0} composed pages · rendering reservations",composition!.Pages.Count):
            simplified?available?T("Lecture continue","Continuous reading"):
                T("Pagination complète indisponible · lecture continue","Complete pagination unavailable · continuous reading"):
            ShowsHistoricalPage?T("Page calculée · profil historique","Calculated page · historical profile"):
            T("Pages calculées · pagination expérimentale","Calculated pages · experimental pagination");
        ToolTip.SetTip(warning,T("Fidélité à Microsoft Word non qualifiée. Consultez les propriétés et diagnostics du document.",
            "Microsoft Word fidelity is unqualified. See document properties and diagnostics."));
        warning.IsVisible=!string.IsNullOrWhiteSpace(warning.Text);
        docPageDiagnostics.IsVisible=available&&HasDocPageReservations;
        docPageDiagnostics.Content=T("Voir les réserves","View reservations");
        status.Text="";
        if(available&&!simplified)SelectPageParagraph(CurrentBlockId);
        UpdateActions();FillPanel();
    }
    void UpdateActions()
    {
        bool available=CurrentPage>0;
        pageActions.IsVisible=available;
        UpdatePageNumberInput(available);
        previous.IsVisible=available&&page>0;next.IsVisible=available&&page<composition!.Pages.Count-1;
        foreach(var control in sizeDependentControls)control.IsVisible=available;
        export.IsEnabled=CanExportCurrentWord&&exportCancellation is null;
        export.IsVisible=CanExportCurrentWord;
        if(closeWordDocument is not null)
        {
            closeWordDocument.IsVisible=inspection is not null;
            closeWordDocument.IsEnabled=exportCancellation is null;
        }
        pageLabel.IsVisible=available||IsSimplifiedReading;
        pageLabel.Text=available?nativePageLease?.Snapshot.Rendering.Pagination==PageCoverage.Partial&&HasDocPageReservations
            ?LocalFormat("pages.doc-number","Page {0} · {1} pages calculées","Page {0} · {1} composed pages",page+1,composition!.Pages.Count)
            :LocalFormat("document.page","Page {0} / {1}","Page {0} / {1}",page+1,composition!.Pages.Count)
            :T("Lecture continue","Continuous reading");
        ToolTip.SetTip(pageLabel,available?T("Pages calculées par Lecteur Word","Pages calculated by Lecteur Word"):
            T("Lecture simplifiée, sans pagination calculée","Simplified reading, without calculated pages"));
        if(marksToggle is not null)marksToggle.IsVisible=available||IsSimplifiedReading;
        UpdatePageViewButtons();UpdateFacts(available);UpdateRuler();UpdateNativeSelection();UpdatePageMarks();UpdateCopyActions();
    }
    void ShowPanel(string mode)
    {
        CloseReadingContext();navMode=mode;navVisible=true;preferElements=false;UpdatePanels();FillPanel();
    }
    void FillPanel()
    {
        EnsureNavigationDocument();
        navigation.Children.Clear();outlineActions.Clear();
        foreach(var thumb in thumbnails)thumb.Dispose();thumbnails.Clear();
        navigation.Children.Add(new TextBlock{Text=T("NAVIGATION","NAVIGATION"),FontSize=11,FontWeight=FontWeight.Bold,Margin=new Thickness(0,4,0,1)});
        navigation.Children.Add(navPosition);UpdateNavigationPosition();
        foreach(var (key,fr,en) in new[]{("pages","Miniatures","Thumbnails"),("outline","Sommaire","Outline"),("bookmarks","Signets","Bookmarks"),("notes","Notes","Notes"),("sections","En-têtes et pieds","Headers and footers"),("search","Recherche","Search"),("diagnostics","Diagnostics","Diagnostics"),("properties","Propriétés","Properties")})
        {
            if(key=="pages"&&(composition?.Available!=true||simplified)||key=="notes"&&readable?.Presentation.Notes.Count is not >0||key=="sections"&&readable?.Presentation.Sections.Any(s=>s.Stories.Count>0)!=true)continue;
            var button=new Button{Content=T(fr,en),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,
                Classes={"reader-flat"},CornerRadius=new CornerRadius(6),MinHeight=28,Padding=new Thickness(7,4)};
            UpdateToggle(button,navMode==key||navMode=="pages"&&simplified&&key=="outline");
            button.Click+=(_,_)=>{navMode=key;FillPanel();};navigation.Children.Add(button);
        }
        foreach(var entry in navigationCommands.Where(entry=>entry.Command.Places.Contains("sidebar",StringComparer.Ordinal)))
            navigation.Children.Add(NavigationCommandButton(entry));
        navItems.Children.Clear();navigation.Children.Add(navItems);
        if(FillNavigationExtensionPanel())return;
        if(navMode=="search")
        {
            navigation.Children.Add(query);
            FillSearch();
        }
        else if(navMode is "outline" or "bookmarks")FillReadingNavigation(navMode=="bookmarks");
        else if(navMode=="notes")FillNotes();
        else if(navMode=="sections")FillSections();
        else if(navMode=="pages"&&simplified&&readable?.Available==true)
            FillReadingNavigation(false);
        else if(navMode=="pages"&&composition?.Available==true)
        {
            foreach(int i in Enumerable.Range(Math.Max(0,page-1),Math.Min(composition.Pages.Count-1,page+1)-Math.Max(0,page-1)+1))
            {
                using var s=ReadingPagePng(composition.Pages[i],.18f);var bitmap=new Bitmap(s);thumbnails.Add(bitmap);var image=new Image{Source=bitmap,Width=108,Height=108*composition.Pages[i].Geometry.Height/composition.Pages[i].Geometry.Width};
                var button=new Button{Content=new StackPanel{Children={image,new TextBlock{Text=(i+1).ToString(CultureInfo.InvariantCulture),HorizontalAlignment=HorizontalAlignment.Center}}},HorizontalAlignment=HorizontalAlignment.Center,BorderThickness=new Thickness(i==page?2:1),Padding=new Thickness(4)};
                ReaderAppearance.Use(button,Button.BorderBrushProperty,i==page?ReaderAppearance.Accent:ReaderAppearance.Line);
                AutomationProperties.SetName(button,T("Page ","Page ")+(i+1));button.Click+=(_,_)=>GoToPage(i);navItems.Children.Add(button);
            }
        }
        else if(navMode=="diagnostics")
        {
            FillDiagnostics();
        }
        else if(navMode=="properties")FillProperties();
        else navItems.Children.Add(new TextBlock{Text=T("Aucun élément qualifié pour cette vue.","No qualified item for this view."),TextWrapping=TextWrapping.Wrap});
    }
    void FillSearch()
    {
        navItems.Children.Clear();
        if(query.Text is {Length:>0} needle&&FillNativePageSearch(needle))return;
        if(readable?.Available==true){FillReadableSearch();return;}
        if(flow?.CanRender==false){navItems.Children.Add(new TextBlock{Text=T("Recherche non qualifiée pour cette structure.","Search unqualified for this structure."),TextWrapping=TextWrapping.Wrap});return;}
            if(flow is not null&&!string.IsNullOrWhiteSpace(query.Text))
            {
                int count=0;foreach(var p in flow.Paragraphs.Where(p=>p.Text.Contains(query.Text,StringComparison.CurrentCultureIgnoreCase)).Take(100))
                {
                    count++;var b=new Button{Content=SearchExcerpt(p.Text),HorizontalAlignment=HorizontalAlignment.Stretch};
                    b.Click+=(_,_)=>{int index=composition?.Pages.ToList().FindIndex(pg=>pg.Lines.Any(l=>l.ParagraphId==p.Id))??-1;if(index>=0)GoToPage(index);};navItems.Children.Add(b);
                }
                navItems.Children.Add(new TextBlock{Text=T("Résultats affichés (max. 100) : ","Shown results (max. 100): ")+count,TextWrapping=TextWrapping.Wrap});
            }
    }
    static string SearchExcerpt(string text)
    {
        // Bound the excerpt by user-perceived characters, without scanning the whole paragraph.
        var elements=StringInfo.GetTextElementEnumerator(text);int end=0;
        for(int count=0;count<32&&elements.MoveNext();count++)end=elements.ElementIndex+elements.GetTextElement().Length;
        return end<text.Length?text[..end]+"…":text;
    }
    void OnWorkspaceKeys(object? sender,KeyEventArgs e)
    {
        if(HandleCopyKeys(e)){e.Handled=true;return;}
        if(e.Key==Key.F6&&e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            FocusWorkspaceRegion(e.KeyModifiers==KeyModifiers.Shift);e.Handled=true;return;
        }
        if(ReadNavigationShortcut(e)){e.Handled=true;return;}
        if(e.KeyModifiers!=KeyModifiers.None)return;
        switch(e.Key)
        {
            case Key.F7 when CurrentPage>0:ToggleRuler();break;
            case Key.F8:ToggleElements();break;
            case Key.F9:ToggleNavigation();break;
            default:return;
        }
        e.Handled=true;
    }

    void OnKeys(object? sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape&&notePane.IsVisible){DismissNote(false);e.Handled=true;return;}
        if(e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if(e.Key==Key.O){_=ChooseOpen();e.Handled=true;}
            else if(e.Key==Key.W){CloseWordDocument();e.Handled=true;}
            else if(e.Key==Key.F){ShowPanel("search");query.Focus();e.Handled=true;}
            else if(e.Key is Key.OemPlus or Key.Add){SetZoom(Zoom+.1);e.Handled=true;}
            else if(e.Key is Key.OemMinus or Key.Subtract){SetZoom(Zoom-.1);e.Handled=true;}
            else if(e.Key==Key.D0){SetZoom(1);e.Handled=true;}
            else if(e.Key==Key.D9){FitToWidth();e.Handled=true;}
        }
        else if(!simplified&&e.KeyModifiers.HasFlag(KeyModifiers.Alt)&&e.Key==Key.Left){GoToPage(page-1);e.Handled=true;}
        else if(!simplified&&e.KeyModifiers.HasFlag(KeyModifiers.Alt)&&e.Key==Key.Right){GoToPage(page+1);e.Handled=true;}
        else if(e.Key==Key.Escape){pending?.Cancel();exportCancellation?.Cancel();}
    }
}
