using System.Xml.Linq;

namespace LecteurWord.Flow;

internal sealed partial class StructuredPublication
{
    const string MathNamespace="{http://schemas.openxmlformats.org/officeDocument/2006/math}";

    internal static MarkdownPublication.Package CompileMarkdown(PublicationSource source,PublicationRequest request,CancellationToken token)
    {
        if(source.Pagination?.Typography is null||source.Semantic is null)
            return new(Publications.Blocked("EXPORT_SEMANTIC_UNAVAILABLE","Le texte sémantique du document est indisponible."),"",[]);
        var book=new StructuredPublication(source,ExportFormat.Markdown,token,policy:request.Policy,textOnly:request.MarkdownTextOnly);
        try
        {
            var body=book.BuildBody();
            var package=MarkdownPublication.Compile(book,body,request,token);
            var contents=book.ReviewConservation();
            return package with {Plan=new("markdown-gfm-v1",[..book.Features],[..book.Issues])
                {Reservations=[..book.reservations],Contents=contents}};
        }
        catch(InvalidDataException error)
        {
            return new(Publications.Blocked("EXPORT_MARKDOWN_INVALID",error.Message),"",[]);
        }
    }

    void OmitMarkdownDrawing(SemanticSource origin)
    {
        Reserve(textOnly?"EXPORT_MARKDOWN_GRAPHICS_OMITTED":"EXPORT_MARKDOWN_DRAWING_UNAVAILABLE",origin,
            textOnly?"Illustration omise par l’option texte structuré.":"Illustration sans aperçu passif compatible.");
        Represent(origin.NodeId,PublicationRepresentation.Presentation);
    }

    IEnumerable<string> MarkdownObjectStories(string id)
    {
        if(floatingObjects.TryGetValue(id,out var drawing))
        {
            var stories=drawing.Frames.Select(f=>f.Frame.StoryId).Where(s=>s.Length>0).Distinct().ToArray();
            if(stories.Length>0)return stories;
        }
        return RecoverTextBox(id) is {} story?[story]:[];
    }

    bool IsMarkdownQuote(LayoutParagraph paragraph)
    {
        static string Normalize(string? value)=>new((value??"").Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
        var declared=model.Styles.FirstOrDefault(s=>s.DeclaredId==paragraph.StyleId);
        var name=declared is not null&&model.ChildId(declared.Id,"name") is {} id?model.Attribute(id,"val"):null;
        return Normalize(paragraph.StyleId) is "quote" or "intensequote" or "blockquote" or "citation"||
            Normalize(name) is "quote" or "intensequote" or "blockquote" or "citation" or "citationintense" or "zitat";
    }

    bool MarkdownStrike(string id)
    {
        bool? Read(string? properties)
        {
            if(properties is null)return null;
            var values=new[]{"strike","dstrike"}.Select(name=>model.ChildId(properties,name)).OfType<string>().ToArray();
            return values.Length==0?null:values.Any(value=>model.Attribute(value,"val") is not ("0" or "off" or "false"));
        }
        string? run=id;
        while(run is not null&&model.Element(run).Kind is not (SemanticKind.Run or SemanticKind.Paragraph))
            run=model.ParentId(run);
        if(run is null||model.Element(run).Kind!=SemanticKind.Run)return false;
        var direct=model.ChildId(run,"rPr");
        if(Read(direct) is bool value)return value;
        string? declared=direct is not null&&model.ChildId(direct,"rStyle") is {} style?model.Attribute(style,"val"):null;
        var paragraph=ParagraphOf(model,run);
        return FromStyle(declared,"character")??FromStyle(paragraph is null?null:Paragraph(paragraph)?.StyleId,"paragraph")??false;

        bool? FromStyle(string? target,string kind)
        {
            var visited=new HashSet<string>(StringComparer.Ordinal);
            while(target is not null&&visited.Add(target)&&model.Styles.FirstOrDefault(s=>s.DeclaredId==target&&s.Type==kind) is {} found)
            {
                if(Read(model.ChildId(found.Id,"rPr")) is bool resolved)return resolved;
                target=found.ParentId;
            }
            return null;
        }
    }

    void AddMarkdownMath(string paragraph,List<(int Index,Inline Item)> items)
    {
        Walk(paragraph);
        void Walk(string id)
        {
            foreach(var child in model.Children(id))
            {
                token.ThrowIfCancellationRequested();
                if(child.Coverage==SemanticCoverage.InactiveAlternative||child.Kind is SemanticKind.Property or SemanticKind.Drawing||
                    child.Kind==SemanticKind.Paragraph)continue;
                if(model.Name(child.Id)==MathNamespace+"oMath")
                {
                    var subtree=new HashSet<string>(StringComparer.Ordinal);
                    var text=new List<string>();
                    Collect(child.Id);
                    items.RemoveAll(p=>subtree.Contains(p.Item.Source.NodeId));
                    var origin=model.Source(child.Id);
                    if(Equation(child.Id) is {Length:>0} formula)
                        items.Add((child.Order,new(origin,formula,null,null,Field:"MARKDOWN_MATH")));
                    else
                    {
                        string fallback=string.Concat(text);
                        items.Add((child.Order,new(origin,fallback.Length>0?fallback:"[Équation indisponible / Equation unavailable]",null,null)));
                        Reserve("EXPORT_MARKDOWN_MATH_TEXT",origin,"Les caractères de l’équation restent lisibles. Sa structure mathématique est hors du profil.");
                    }
                    continue;

                    void Collect(string node)
                    {
                        token.ThrowIfCancellationRequested();
                        subtree.Add(node);
                        if(model.Element(node).Kind==SemanticKind.Text&&model.RawText(node) is {} value)text.Add(value);
                        foreach(var element in model.Children(node))Collect(element.Id);
                    }
                }
                else Walk(child.Id);
            }
        }
    }

    string? Equation(string id)
    {
        token.ThrowIfCancellationRequested();
        string name=model.Name(id);
        if(model.Element(id).Kind==SemanticKind.Text&&model.RawText(id) is {} text)
            return string.Concat(text.Select(c=>c switch
            {
                '\\'=>@"\backslash{}", '{'=>@"\{", '}'=>@"\}", '%'=>@"\%", '#'=>@"\#", '&'=>@"\&", '$'=>@"\$",
                '_'=>@"\_", '^'=>@"\hat{}", '~'=>@"\sim{}", '<'=>@"\lt{}", '>'=>@"\gt{}", '`'=>@"\prime{}", _=>c.ToString()
            }));
        if(!name.StartsWith(MathNamespace,StringComparison.Ordinal))return null;
        name=name[MathNamespace.Length..];
        if(name.EndsWith("Pr",StringComparison.Ordinal))return "";
        var children=model.Children(id).ToArray();
        string? Part(string name)
        {
            var part=children.FirstOrDefault(c=>model.Name(c.Id)==MathNamespace+name);
            return part.Id is null?null:Equation(part.Id);
        }
        if(name=="f")return Part("num") is {} num&&Part("den") is {} den?$@"\frac{{{num}}}{{{den}}}":null;
        if(name=="sSup")return Part("e") is {} e&&Part("sup") is {} sup?$"{{{e}}}^{{{sup}}}":null;
        if(name=="sSub")return Part("e") is {} b&&Part("sub") is {} sub?$"{{{b}}}_{{{sub}}}":null;
        if(name=="sSubSup")return Part("e") is {} basis&&Part("sub") is {} lower&&Part("sup") is {} upper?$"{{{basis}}}_{{{lower}}}^{{{upper}}}":null;
        if(name=="rad")return Part("e") is {} radicand?
            Part("deg") is {Length:>0} degree?$@"\sqrt[{degree}]{{{radicand}}}":$@"\sqrt{{{radicand}}}":null;
        if(name is not ("oMath" or "r" or "t" or "e" or "num" or "den" or "sub" or "sup" or "deg"))return null;
        var parts=children.Select(c=>Equation(c.Id)).ToArray();
        return parts.Any(p=>p is null)?null:string.Concat(parts);
    }
}
