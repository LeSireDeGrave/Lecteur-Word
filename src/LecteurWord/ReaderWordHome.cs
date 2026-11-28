using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace LecteurWord;

public sealed partial class ReaderWindow
{
    Button? wordHome, closeWordDocument;
    readonly TextBlock wordHomeTitle = new() { FontSize=24, FontWeight=FontWeight.SemiBold,
        TextAlignment=TextAlignment.Center, TextWrapping=TextWrapping.Wrap };
    readonly TextBlock wordHomeHint = new() { FontSize=14, TextAlignment=TextAlignment.Center, TextWrapping=TextWrapping.Wrap };
    bool filePickerOpen;
    readonly Func<FilePickerOpenOptions, Task<IReadOnlyList<IStorageFile>>>? wordPicker;

    bool CanExportCurrentWord => inspection?.Manifest.InspectionComplete==true;

    internal static bool AcceptsWordExtension(string path) =>
        Path.GetExtension(path).Equals(".docx",StringComparison.OrdinalIgnoreCase) ||
        Path.GetExtension(path).Equals(".doc",StringComparison.OrdinalIgnoreCase);

    internal FilePickerOpenOptions WordPickerOptions() => new()
    {
        Title=T("Ouvrir un document Word","Open a Word document"), AllowMultiple=false,
        FileTypeFilter=[
            new FilePickerFileType(T("Documents Word","Word documents")) { Patterns=["*.doc","*.docx"] },
            FilePickerFileTypes.All]
    };

    Button BuildWordHome()
    {
        var folder=Icons.Make("open");
        folder.Width=66;
        folder.Height=66;
        ReaderAppearance.Use(folder,TextElement.ForegroundProperty,ReaderAppearance.Accent);
        var formats=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
            FlowDirection=FlowDirection.LeftToRight,Spacing=20,Children={FormatIcon("DOC"),FormatIcon("DOCX")} };
        var contents=new StackPanel { Spacing=14,IsHitTestVisible=false,MaxWidth=430,
            Children={folder,wordHomeTitle,formats,wordHomeHint} };
        ReaderAppearance.Use(wordHomeHint,TextBlock.ForegroundProperty,ReaderAppearance.Secondary);
        var home=new Button
        {
            Name="WordHome",Classes={"reader-word-home"},Content=contents,Padding=new Thickness(18),
            HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,
            HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
            Cursor=new Cursor(StandardCursorType.Hand),BorderThickness=new Thickness(0)
        };
        wordHome=home;
        Grid.SetRowSpan(home,2);
        home.Click+=async (_,_)=>{if (inspection is null && pending is null) await ChooseOpen();};
        Opened+=(_,_)=>{if (home.IsVisible) home.Focus();};
        return home;

        static Control FormatIcon(string format)
        {
            var icon=Icons.Make("properties");
            icon.Width=32;
            icon.Height=32;
            ReaderAppearance.Use(icon,TextElement.ForegroundProperty,ReaderAppearance.Accent);
            return new StackPanel { Spacing=3,Children={icon,new TextBlock { Text=format,FontSize=12,
                FontWeight=FontWeight.SemiBold,TextAlignment=TextAlignment.Center }} };
        }
    }

    void UpdateWordHome()
    {
        if (wordHome is not {} home) return;
        home.IsVisible=inspection is null;
        wordHomeTitle.Text=T("Ouvrir un document Word","Open a Word document");
        wordHomeHint.Text=T("Cliquez ici ou déposez votre document","Click here or drop your document");
        AutomationProperties.SetName(home,wordHomeTitle.Text);
        AutomationProperties.SetHelpText(home,wordHomeHint.Text);
    }

    string? DisplayWordFormat => inspection?.Manifest.Format switch
    {
        "legacyDoc" => "DOC",
        "docx" => "DOCX",
        _ => null
    };

    string WordFooterText() => DisplayWordFormat is {} format
        ? format + " · " + T("Lecture seule","Read only") : T("Documents Word","Word documents");

    string WordOpenFailure() => inspection?.Manifest.Diagnostics.LastOrDefault()?.Code switch
    {
        "DOC_BINARY_ENCRYPTED" => T("Ce document DOC est chiffré ou protégé par un mot de passe.",
            "This DOC document is encrypted or password-protected."),
        "DOC_BINARY_UNSUPPORTED" => T("Cette variante du format DOC est hors du profil Word 97–2003 pris en charge.",
            "This DOC variant is outside the supported Word 97–2003 profile."),
        "DOC_BINARY_LIMIT" => DiagnosticText("DOC_BINARY_LIMIT",""),
        _ => T("Ce fichier n’a pas pu être lu comme un document Word pris en charge.",
            "This file could not be read as a supported Word document.")
    };

    internal void CloseWordDocument()
    {
        if (inspection is null || exportCancellation is not null) return;
        pending?.Cancel();
        pending=null;
        activeDocumentOperation=null;
        typographyCancellation?.Cancel();
        CloseReadingContext();
        readingList.ItemsSource=null;
        foreach (var image in readingImages.Values) image.Dispose();
        readingImages.Clear();
        readingImagePixels=0;
        ResetPageDeck();
        nativePageLease?.Dispose();
        nativePageLease=null;
        NativePageStatus=null;
        SetNativeSelection(0,[]);
        ResetDocumentCopy(null);
        nativePageGaps=[];
        inspection=null;
        flow=null;
        composition=null;
        readable=null;
        pageModel=null;
        readingParagraphs=new Dictionary<string,LecteurWord.Flow.LayoutParagraph>();
        displayedFonts=null;
        typographyDiagnostics=null;
        documentIndex=null;
        activeDocumentPath=null;
        resumeCandidate=null;
        fileName="";
        page=0;
        CurrentBlockId=null;
        visibleBlockId=null;
        CurrentNoteReferenceId=null;
        CurrentSection=1;
        collapsedOutline.Clear();
        readingView=ReadingView.Unavailable;
        fittingWidth=fittingPage=false;
        navMode="pages";
        cancel.IsVisible=false;
        query.Text="";
        RefreshElements(reset:true);
        UpdateUi();
        if (wordHome is {} home)
        {
            home.IsEnabled=true;
            home.Focus();
        }
        SaveReading(completed:true);
    }
}
