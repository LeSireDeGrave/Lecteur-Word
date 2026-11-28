using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace LecteurWord.Flow;

internal sealed class MarkdownPublication(StructuredPublication book,CancellationToken token)
{
    internal sealed record Resource(string Name,byte[] Bytes);
    internal sealed record Package(PublicationPlan Plan,string Text,IReadOnlyList<Resource> Resources);
    const string ResourcePrefix="\u0001/";
    static readonly JsonSerializerOptions YamlStrings=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    static readonly HashSet<string> HtmlTags=["table","thead","tbody","tr","th","td","p","div","strong","em","del","u","br","ul","ol","li","blockquote","code","sup","sub"];
    static readonly HashSet<string> SvgTags=["svg","g","path","rect","circle","ellipse","line","polyline","polygon","defs","clipPath","text","tspan","title","desc","linearGradient","radialGradient","stop","mask","use"];
    readonly Dictionary<string,string?> assetNames=new(StringComparer.Ordinal);
    readonly Dictionary<string,Resource> assets=new(StringComparer.Ordinal);
    readonly HashSet<string> rawNotes=new(StringComparer.Ordinal);
    readonly HashSet<string> markdownNotes=new(StringComparer.Ordinal);
    readonly HashSet<string> linkTargets=new(StringComparer.Ordinal);

    internal static Package Compile(StructuredPublication book,XElement[] body,PublicationRequest request,CancellationToken token)
    {
        var renderer=new MarkdownPublication(book,token);
        foreach(var link in body.Concat(book.Notes.SelectMany(note=>note.Blocks)).SelectMany(b=>b.DescendantsAndSelf())
            .Where(e=>e.Name.LocalName=="a").Select(Link).OfType<string>().Where(link=>link.StartsWith('#')))
            renderer.linkTargets.Add(link[1..]);
        foreach(var asset in book.Assets)renderer.AddAsset(asset);
        var output=new StringBuilder();
        if(request.MarkdownYaml)WriteYaml(output,book.Metadata);
        if(request.MarkdownTextOnly&&book.Issues.Any(issue=>issue.Code=="EXPORT_MARKDOWN_GRAPHICS_OMITTED"))
            output.Append("> Illustrations omises dans cet export texte / Illustrations omitted in this text export.\n\n");
        foreach(var block in body)
        {
            token.ThrowIfCancellationRequested();
            var text=renderer.Block(block);
            if(text.Length>0)output.Append(text).Append("\n\n");
        }
        var notes=book.Notes.Select(note=>(note.Id,note.Label,Text:string.Join("\n\n",note.Blocks.Select(renderer.Block)))).ToArray();
        foreach(var note in notes.Where(n=>renderer.markdownNotes.Contains(n.Id)))
            output.Append("[^").Append(note.Id).Append("]: ").Append(note.Text.Replace("\n","\n    ")).Append("\n\n");
        foreach(var note in notes.Where(n=>renderer.rawNotes.Contains(n.Id)))
            output.Append("<a name=\"lw-note-").Append(note.Id).Append("\"></a>\n\n")
                .Append("**").Append(Escape(note.Label)).Append(".** ").Append(note.Text).Append("\n\n");
        book.Feature("markdown",PublicationRetention.Structured,null,"CommonMark, extensions GFM et ressources passives locales.");
        return new(new("markdown-gfm-v1",[],[]),output.ToString().TrimEnd()+"\n",renderer.assets.Values.ToArray());
    }

    static void WriteYaml(StringBuilder output,PublicationMetadata m)
    {
        output.Append("---\n");
        foreach(var pair in new (string Key,string? Value)[] {("title",m.Title),("author",m.Author),("subject",m.Subject),
            ("description",m.Description),("keywords",m.Keywords),("language",m.Language),
            ("created",m.Created?.ToString("O",CultureInfo.InvariantCulture)),("modified",m.Modified?.ToString("O",CultureInfo.InvariantCulture))})
            if(pair.Value is {Length:>0})output.Append(pair.Key).Append(": ").Append(JsonSerializer.Serialize(pair.Value,YamlStrings)).Append('\n');
        output.Append("---\n\n");
    }

    void AddAsset(StructuredPublication.Asset asset)
    {
        token.ThrowIfCancellationRequested();
        string? extension=asset.Mime switch
        {
            "image/png"=>".png","image/jpeg"=>".jpg","image/svg+xml" when PassiveSvg(asset.Data)=>".svg",_=>null
        };
        if(extension is null)
        {
            book.Reserve("EXPORT_MARKDOWN_ASSET_UNSAFE",(LecteurWord.DocxCore.SourceLocation?)null,"Ressource graphique hors du profil passif.");
            assetNames.Add(asset.Path,null);
            return;
        }
        string hash=Convert.ToHexStringLower(SHA256.HashData(asset.Data))+extension;
        assets.TryAdd(hash,new(hash,asset.Data));
        assetNames.Add(asset.Path,hash);
    }

    static bool PassiveSvg(byte[] data)
    {
        try
        {
            using var reader=XmlReader.Create(new MemoryStream(data),new XmlReaderSettings
            {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32L*1024*1024});
            var root=XElement.Load(reader);
            return root.Name==StructuredPublication.Svg+"svg"&&root.DescendantsAndSelf().All(e=>
                e.Name.Namespace==StructuredPublication.Svg&&SvgTags.Contains(e.Name.LocalName)&&e.Attributes().All(a=>
                    a.IsNamespaceDeclaration||(!a.Name.LocalName.StartsWith("on",StringComparison.OrdinalIgnoreCase)&&
                    a.Name.LocalName is not ("style" or "base")&&
                    (a.Name.LocalName!="href"||a.Value.StartsWith('#'))&&
                    (!a.Value.Contains("url(",StringComparison.OrdinalIgnoreCase)||a.Value.StartsWith("url(#",StringComparison.Ordinal)&&
                        a.Value.EndsWith(')')&&a.Value[5..^1].All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_')))));
        }
        catch(XmlException){return false;}
    }

    string Block(XElement element)
    {
        token.ThrowIfCancellationRequested();
        string tag=element.Name.LocalName;
        if(tag=="table")return Table(element);
        if(tag is "ul" or "ol")return List(element);
        if(tag is "div" or "aside" or "section")return JoinBlocks(element.Elements());
        if(tag=="blockquote")return Quote(JoinBlocks(element.Elements()));
        var bookmarks=element.Elements().Where(e=>!e.HasElements&&e.Value.Length==0&&Id(e) is not null).ToArray();
        string content=Inlines(element.Nodes().Where(node=>node is not XElement e||!bookmarks.Contains(e))).Trim();
        var anchors=bookmarks.Select(Id).OfType<string>().ToList();
        if(Id(element) is {} id&&linkTargets.Contains(id))anchors.Insert(0,id);
        string anchor=string.Join('\n',anchors.Select(a=>$"<a name=\"{a}\"></a>"));
        if(content.Length==0)return anchor;
        if(tag.Length==2&&tag[0]=='h'&&tag[1] is >= '1' and <= '6')
            content=new string('#',tag[1]-'0')+" "+content.Replace("  \n"," ").Replace('\n',' ');
        else if((string?)element.Attribute("data-quote")=="true")content=Quote(content);
        return anchor.Length==0?content:anchor+"\n\n"+content;
    }

    string JoinBlocks(IEnumerable<XElement> blocks)=>string.Join("\n\n",blocks.Select(Block).Where(b=>b.Length>0));
    static string Quote(string value)=>string.Join('\n',value.Split('\n').Select(line=>"> "+line));

    string List(XElement list)
    {
        bool ordered=list.Name.LocalName=="ol";
        int number=Number(list,"start",1);
        var lines=new List<string>();
        foreach(var item in list.Elements())
        {
            token.ThrowIfCancellationRequested();
            number=Number(item,"value",number);
            string marker=ordered?$"{Math.Clamp(number,1,999999999)}. ":"- ";
            string indent=new(' ',marker.Length);
            string content=JoinBlocks(item.Elements());
            // Keep the anchor inside the item and preserve indented continuation blocks.
            if(content.StartsWith("<a name=",StringComparison.Ordinal))content=content.Replace("</a>\n\n","</a> ",StringComparison.Ordinal);
            lines.Add(marker+content.Replace("\n","\n"+indent,StringComparison.Ordinal));
            if(number<int.MaxValue)number++;
        }
        return string.Join('\n',lines);
    }

    static int Number(XElement node,string name,int fallback)=>int.TryParse((string?)node.Attribute(name),
        NumberStyles.None,CultureInfo.InvariantCulture,out int result)?result:fallback;

    string Table(XElement table)
    {
        var rows=table.Elements().SelectMany(e=>e.Name.LocalName=="tr"?[e]:e.Elements()).ToArray();
        int columns=rows.FirstOrDefault()?.Elements().Count()??0;
        if(columns>0&&rows[0].Elements().All(e=>e.Name.LocalName=="th")&&
            rows.All(r=>r.Elements().Count()==columns&&r.Elements().All(cell=>
                cell.Attribute("colspan") is null&&cell.Attribute("rowspan") is null&&
                cell.Elements().Count()==1&&cell.Elements().Single().Name.LocalName=="p"&&
                !cell.Descendants().Any(e=>e.Name.LocalName=="table"))))
        {
            string Row(XElement row)=>"| "+string.Join(" | ",row.Elements()
                .Select(cell=>Inlines(cell.Elements().Single().Nodes()).Trim().Replace("  \n","<br>").Replace("\n","<br>")))+" |";
            return string.Join('\n',new[]{Row(rows[0]),"| "+string.Join(" | ",Enumerable.Repeat("---",columns))+" |"}
                .Concat(rows.Skip(1).Select(Row)));
        }
        return SafeHtml(table);
    }

    string Inlines(IEnumerable<XNode> nodes)=>string.Concat(nodes.Select(Inline));
    string Inline(XNode node)
    {
        token.ThrowIfCancellationRequested();
        if(node is XText text)return Escape(text.Value).Replace("\n","  \n").Replace("\t","&#9;");
        if(node is not XElement e)return "";
        string tag=e.Name.LocalName;
        if((string?)e.Attribute("data-math")=="true")
            return "$`"+e.Value.Replace('\r',' ').Replace('\n',' ')+"`$";
        if(tag=="img")return Image(e,false);
        if(tag=="br")return "  \n";
        string value=Inlines(e.Nodes());
        if(tag=="a"&&Link(e) is {} link)
        {
            if(IsNote(e)&&link.StartsWith('#'))
            {
                markdownNotes.Add(link[1..]);
                return "[^"+link[1..]+"]";
            }
            return $"[{value}](<{link}>)";
        }
        var (bold,italic,strike,underline)=Styles(e);
        if(strike)value=Wrap(value,"~~","~~");
        if(italic)value=Wrap(value,"*","*");
        if(bold)value=Wrap(value,"**","**");
        if(underline)value=Wrap(value,"<u>","</u>");
        return (Id(e) is {} id?$"<a name=\"{id}\"></a>":"")+value;
    }

    string SafeHtml(XNode node)
    {
        token.ThrowIfCancellationRequested();
        if(node is XText value)return WebUtility.HtmlEncode(value.Value).Replace("\n","<br>");
        if(node is not XElement e)return "";
        string tag=e.Name.LocalName;
        if(tag=="img")return Image(e,true);
        string content=string.Concat(e.Nodes().Select(SafeHtml));
        string id=Id(e) is {} anchor?$"<a name=\"{anchor}\"></a>":"";
        if(tag=="a"&&Link(e) is {} link)
        {
            if(IsNote(e)&&link.StartsWith('#'))
            {
                rawNotes.Add(link[1..]);
                return $"<sup><a href=\"#lw-note-{link[1..]}\">{content}</a></sup>";
            }
            return id+$"<a href=\"{WebUtility.HtmlEncode(link)}\">{content}</a>";
        }
        if(!HtmlTags.Contains(tag))
        {
            var (bold,italic,strike,underline)=Styles(e);
            if(bold)content="<strong>"+content+"</strong>";
            if(italic)content="<em>"+content+"</em>";
            if(strike)content="<del>"+content+"</del>";
            if(underline)content="<u>"+content+"</u>";
            return id+content;
        }
        string attributes="";
        foreach(string name in new[]{"rowspan","colspan","start","value"})
            if(Number(e,name,0) is >0 and <=999999999 and var count)attributes+=$" {name}=\"{count}\"";
        return id+(tag=="br"?"<br>":$"<{tag}{attributes}>{content}</{tag}>");
    }

    static bool IsNote(XElement element)=>(string?)element.Attribute(StructuredPublication.Epub+"type")=="noteref";
    static string? Id(XElement element)=>(string?)element.Attribute("id") is {Length:>0 and <200} id&&
        id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_')?id:null;
    static string? Link(XElement element)
    {
        string? value=(string?)element.Attribute("href");
        if(value is {Length:>1 and <200}&&value[0]=='#'&&value[1..].All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))return value;
        return Publications.SafeUrl(value)?.Replace("<","%3C").Replace(">","%3E").Replace("\\","%5C");
    }

    string Image(XElement element,bool html)
    {
        string? name=assetNames.GetValueOrDefault((string?)element.Attribute("src")??"");
        string alt=(string?)element.Attribute("alt")??"Illustration";
        if(name is null)return Escape("[Illustration indisponible / Illustration unavailable]");
        if(html)return $"<img src=\"{ResourcePrefix}{name}\" alt=\"{WebUtility.HtmlEncode(alt)}\">";
        return $"![{Escape(alt.Replace('\r',' ').Replace('\n',' '))}](<{ResourcePrefix}{name}>)";
    }

    static (bool Bold,bool Italic,bool Strike,bool Underline) Styles(XElement element)
    {
        var style=((string?)element.Attribute("style")??"").Split(';');
        return (style.Contains("font-weight:bold"),style.Contains("font-style:italic"),
            (string?)element.Attribute("data-strike")=="true",style.Contains("text-decoration-line:underline"));
    }

    static string Wrap(string value,string prefix,string suffix)
    {
        string core=value.Trim();
        if(core.Length==0)return value;
        int start=value.IndexOf(core,StringComparison.Ordinal);
        return value[..start]+prefix+core+suffix+value[(start+core.Length)..];
    }

    static string Escape(string value)
    {
        var text=new StringBuilder(value.Length);
        foreach(char c in value)
        {
            if(c=='&')text.Append("&amp;");
            else if(c=='<')text.Append("&lt;");
            else if(c=='>')text.Append("&gt;");
            else if(c is '\n' or '\t'||!char.IsControl(c))
            {
                if(c is '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']' or '#' or '+' or '-' or '.' or '!' or '|' or '~' or '$')
                    text.Append('\\');
                text.Append(c);
            }
        }
        return text.ToString();
    }

    internal static string ResourceDirectory(string path)
    {
        string filename=Path.GetFileName(path);
        string slug=new(Path.GetFileNameWithoutExtension(filename).Where(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_').Take(32).ToArray());
        var hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(filename)))[..16];
        return Path.Combine(Path.GetDirectoryName(path)!,"resources-"+(slug.Length==0?"document":slug)+"-"+hash);
    }

    internal static string Write(Package package,string path,string stage,(long Length,DateTime LastWriteTimeUtc,DateTime CreationTimeUtc)? original,
        ExportBudget budget,IProgress<PublicationProgress>? progress,CancellationToken token)
    {
        string resourceDirectory=ResourceDirectory(path),resourceStage=stage+".resources";
        bool movedResources=false,committed=false;
        try
        {
            if(package.Resources.Count>0)
            {
                if(Path.Exists(resourceDirectory)||new DirectoryInfo(resourceDirectory).LinkTarget is not null)
                    throw new IOException("EXPORT_MARKDOWN_RESOURCES_EXIST");
                if(OperatingSystem.IsWindows())Directory.CreateDirectory(resourceStage);
                else Directory.CreateDirectory(resourceStage,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
            }
            var bytes=Encoding.UTF8.GetBytes(package.Text.Replace(ResourcePrefix,Path.GetFileName(resourceDirectory)+"/",StringComparison.Ordinal));
            WriteChecked(stage,bytes);
            int done=1,total=package.Resources.Count+1;
            progress?.Report(new("write",done,total));
            foreach(var resource in package.Resources)
            {
                WriteChecked(Path.Combine(resourceStage,resource.Name),resource.Bytes);
                progress?.Report(new("write",++done,total));
            }
            progress?.Report(new("verify",1,1));
            budget.Check(0);
            var target=new FileInfo(path);
            if(target.LinkTarget is not null||original is {} known&&
                (!target.Exists||known!=(target.Length,target.LastWriteTimeUtc,target.CreationTimeUtc)))
                throw new IOException("EXPORT_DESTINATION_CHANGED");
            if(package.Resources.Count>0)
            {
                Directory.Move(resourceStage,resourceDirectory);
                movedResources=true;
            }
            token.ThrowIfCancellationRequested();
            File.Move(stage,path,overwrite:original is not null);
            committed=true;
            return path;
        }
        finally
        {
            if(!committed&&movedResources)Directory.Delete(resourceDirectory,true);
            if(Directory.Exists(resourceStage))Directory.Delete(resourceStage,true);
            if(File.Exists(stage))File.Delete(stage);
        }

        void WriteChecked(string filename,byte[] bytes)
        {
            using(var file=budget.Create(filename))
                for(int offset=0;offset<bytes.Length;offset+=65536)
                    file.Write(bytes.AsSpan(offset,Math.Min(65536,bytes.Length-offset)));
            using var input=File.OpenRead(filename);
            Span<byte> buffer=stackalloc byte[4096];
            for(int offset=0;offset<bytes.Length;offset+=buffer.Length)
            {
                token.ThrowIfCancellationRequested();
                var span=buffer[..Math.Min(buffer.Length,bytes.Length-offset)];
                input.ReadExactly(span);
                if(!span.SequenceEqual(bytes.AsSpan(offset,span.Length)))throw new IOException("EXPORT_MARKDOWN_WRITE_VERIFY");
            }
            if(input.ReadByte()!=-1)throw new IOException("EXPORT_MARKDOWN_WRITE_VERIFY");
        }
    }
}
