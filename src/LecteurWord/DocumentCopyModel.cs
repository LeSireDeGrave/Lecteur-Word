using System.Globalization;
using System.Net;
using System.Text;
using LecteurWord.Flow;

namespace LecteurWord;

internal readonly record struct CopyRange(int Start,int End)
{
    internal bool Empty=>Start>=End;
    internal bool Overlaps(CopyRange other)=>Start<other.End&&End>other.Start;
    internal static CopyRange Between(int first,int last)=>new(Math.Min(first,last),Math.Max(first,last));
}

internal sealed record CopyPayload(string Text,string Html);

/// <summary>Selectable source text, with one UTF-16 coordinate space for all reader views.</summary>
internal sealed class DocumentCopyModel
{
    sealed record Run(CopyRange Range,bool Bold,bool Italic,bool Underline,string? Link);
    sealed record Paragraph(string Id,CopyRange Range,int Heading,string? List,int? Number,string? Table,string? Row,string? Cell,
        int Columns,IReadOnlyList<Run> Runs);
    readonly record struct SourceMap(int Offset,int Length,int Origin);

    readonly string text;
    readonly Paragraph[] paragraphs;
    readonly Dictionary<string,Paragraph> byParagraph;
    readonly Dictionary<string,SourceMap> bySource;
    readonly int[] graphemes;

    DocumentCopyModel(string text,List<Paragraph> paragraphs,Dictionary<string,SourceMap> bySource)
    {
        this.text=text;
        this.paragraphs=paragraphs.ToArray();
        byParagraph=paragraphs.ToDictionary(p=>p.Id,StringComparer.Ordinal);
        this.bySource=bySource;
        graphemes=[..StringInfo.ParseCombiningCharacters(text),text.Length];
    }

    internal CopyRange All=>new(0,text.Length);
    internal CopyRange? ParagraphAt(string id)=>byParagraph.TryGetValue(id,out var block)?block.Range:null;
    internal CopyRange ParagraphAt(int position)
    {
        int index=FirstParagraph(Math.Min(position,text.Length));
        return index<paragraphs.Length?paragraphs[index].Range:All;
    }
    internal string? ParagraphIdAt(int position)=>paragraphs.ElementAtOrDefault(FirstParagraph(position))?.Id;

    internal CopyRange? Source(string id,int start,int end)
    {
        if(!bySource.TryGetValue(id,out var entry))return null;
        int left=Math.Clamp(start-entry.Origin,0,entry.Length),right=Math.Clamp(end-entry.Origin,0,entry.Length);
        return new(entry.Offset+left,entry.Offset+right);
    }

    internal CopyRange? Source(SemanticSource source)=>
        source.Span is {} span?Source(source.NodeId,span.Start,span.EndExclusive):Source(source.NodeId,0,int.MaxValue);

    internal static DocumentCopyModel Build(ReadableDocument document,ReaderDocumentIndex index,
        IReadOnlyDictionary<string,LayoutParagraph> layout,CancellationToken cancellation=default)
    {
        var presentation=document.Presentation;
        var text=new StringBuilder();
        var paragraphs=new List<Paragraph>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var sources=new Dictionary<string,SourceMap>(StringComparer.Ordinal);
        var notes=presentation.Notes.Values.Where(note=>note.Verified).DistinctBy(note=>note.Content.FirstOrDefault()?.Id);
        foreach(var block in presentation.BodyBlocks)Visit(block);
        foreach(var note in notes)
            foreach(var block in note.Content)Visit(block);
        foreach(var story in presentation.Sections.SelectMany(s=>s.Stories).Where(s=>s.Verified))
            foreach(var block in story.Content)Visit(block);
        return new(text.ToString(),paragraphs,sources);

        void Visit(ReadableBlock block,string? table=null,string? row=null,string? cell=null,int span=1)
        {
            cancellation.ThrowIfCancellationRequested();
            if(block.Hidden||presentation.HiddenNodes.Contains(block.Id)||presentation.FieldDetailNodes.Contains(block.Id)||
                block.Kind=="note"||block.Revision=="deleted")return;
            switch(block.Kind)
            {
                case "table": table=block.Id;row=cell=null;break;
                case "row": row=block.Id;break;
                case "cell": cell=block.Id;span=block.ColumnSpan;break;
                case "paragraph":
                case "heading":
                    if(!seen.Add(block.Id))return;
                    if(paragraphs.Count>0)text.Append('\n');
                    int start=text.Length;
                    var runs=new List<Run>();
                    var properties=layout.GetValueOrDefault(block.Id);
                    var styles=properties?.Runs.ToLookup(r=>r.Id,StringComparer.Ordinal);
                    Inline(block,null);
                    paragraphs.Add(new(block.Id,new(start,text.Length),block.HeadingLevel,block.ListLabel,
                        properties?.List?.Counter is >0 and var number?number:null,
                        table,row,cell,Math.Max(1,span),runs));
                    return;

                    void Inline(ReadableBlock child,string? link)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if(child.Hidden||child.Revision=="deleted"||presentation.FieldDetailNodes.Contains(child.Id)||
                           child.Kind is "image" or "note" ||
                           child.Kind=="field"&&presentation.Fields.GetValueOrDefault(child.Id) is not {Matched:true})return;
                        link=Publications.SafeUrl(child.LinkTarget)??link;
                        if(child.Kind=="text"||child.Kind=="break"&&child.Text=="\n")
                        {
                            var value=child.Text;
                            if(value.Length==0)return;
                            int at=text.Length;
                            text.Append(value);
                            sources.TryAdd(child.Id,new(at,value.Length,0));
                            if(index.MarkTexts.TryGetValue(child.Id,out var locations))
                                foreach(var part in locations)
                                    if(part.Start+part.Text.Length<=value.Length)
                                        sources.TryAdd(part.Source.NodeId,new(at+part.Start,part.Text.Length,part.Source.Span?.Start??0));
                            var style=styles?[child.Id].FirstOrDefault()?.Style;
                            runs.Add(new(new(at,text.Length),style?.Bold??child.Bold,style?.Italic??child.Italic,
                                style?.Underline??child.Underline,link));
                        }
                        foreach(var nested in child.Children)Inline(nested,link);
                    }
            }
            foreach(var child in block.Children)Visit(child,table,row,cell,span);
        }
    }

    internal int Snap(int position,bool forward=false)
    {
        int at=Array.BinarySearch(graphemes,Math.Clamp(position,0,text.Length));
        return at>=0?graphemes[at]:graphemes[forward?~at:~at-1];
    }

    internal int Step(int position,bool forward)
    {
        int at=Array.BinarySearch(graphemes,Snap(position));
        return graphemes[Math.Clamp(at+(forward?1:-1),0,graphemes.Length-1)];
    }

    internal CopyRange WordAt(int position)
    {
        var region=ParagraphAt(position);
        if(region.Empty)return region;
        int at=Snap(Math.Clamp(position,region.Start,region.End-1));
        if(TextUnicode.WordRange(text.AsSpan(region.Start,region.End-region.Start),at-region.Start) is {} word)
            return new(Snap(region.Start+word.Start),Snap(region.Start+word.EndExclusive,true));
        int left=at,right=Step(at,true);
        if(!WordCharacter(at))return new(left,right);
        while(left>region.Start&&WordCharacter(Step(left,false)))left=Step(left,false);
        while(right<region.End&&WordCharacter(right))right=Step(right,true);
        return new(left,right);
    }

    bool WordCharacter(int at)=>char.GetUnicodeCategory(text,at) is UnicodeCategory.UppercaseLetter or
        UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or
        UnicodeCategory.OtherLetter or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation;

    internal string Excerpt(CopyRange range)
    {
        int end=Snap(Math.Min(range.End,range.Start+45));
        return text[range.Start..end].Replace('\n',' ').Replace('\t',' ').Trim()+(end<range.End?"…":"");
    }

    internal static CopyRange[] Union(IEnumerable<CopyRange> ranges)
    {
        var result=new List<CopyRange>();
        foreach(var range in ranges.Where(r=>!r.Empty).OrderBy(r=>r.Start).ThenBy(r=>r.End))
        {
            if(result.Count>0&&range.Start<=result[^1].End)
                result[^1]=new(result[^1].Start,Math.Max(result[^1].End,range.End));
            else result.Add(range);
        }
        return result.ToArray();
    }

    int FirstParagraph(int position)
    {
        int first=0,end=paragraphs.Length;
        while(first<end)
        {
            int middle=(first+end)/2;
            if(paragraphs[middle].Range.End<position)first=middle+1;
            else end=middle;
        }
        return first;
    }

    internal CopyPayload Format(IEnumerable<CopyRange> ranges)
    {
        var plain=new StringBuilder();
        var html=new StringBuilder();
        foreach(var range in Union(ranges))
        {
            if(plain.Length>0)plain.Append('\n');
            Paragraph? previous=null;
            string? list=null;
            int first=FirstParagraph(range.Start);
            for(int i=first;i<paragraphs.Length&&paragraphs[i].Range.Start<range.End;i++)
            {
                var block=paragraphs[i];
                int left=Math.Max(block.Range.Start,range.Start),right=Math.Min(block.Range.End,range.End);
                if(left>=right&&!block.Range.Empty)continue;
                bool sameTable=block.Table is not null&&previous?.Table==block.Table;
                bool sameRow=sameTable&&previous?.Row==block.Row;
                bool sameCell=sameRow&&previous?.Cell==block.Cell;
                bool item=block.List is not null&&block.Table is null;
                string? listTag=item?block.Number is null?"ul":"ol":null;
                if(previous is not null)plain.Append(sameRow&&!sameCell?'\t':'\n');
                if(list is not null&&list!=listTag){html.Append("</").Append(list).Append('>');list=null;}
                if(!sameTable&&previous?.Table is not null)html.Append("</td></tr></table>");
                if(block.Table is not null)
                {
                    if(!sameTable)html.Append("<table><tr>");
                    else if(!sameRow)html.Append("</td></tr><tr>");
                    else if(!sameCell)html.Append("</td>");
                    if(!sameCell)html.Append("<td colspan=\"").Append(block.Columns).Append("\">");
                }
                if(listTag is not null&&list is null){html.Append('<').Append(listTag).Append('>');list=listTag;}
                string tag=item?"li":block.Heading>0?"h"+Math.Min(6,block.Heading):"p";
                html.Append('<').Append(tag);
                if(item&&block.Number is int ordinal)html.Append(" value=\"").Append(ordinal).Append('"');
                html.Append(" style=\"white-space:pre-wrap\">");
                if(block.List is {} label&&left==block.Range.Start)plain.Append(label).Append(' ');
                plain.Append(text,left,right-left);
                foreach(var run in block.Runs)
                {
                    int a=Math.Max(left,run.Range.Start),b=Math.Min(right,run.Range.End);
                    if(a>=b)continue;
                    if(run.Link is not null)html.Append("<a href=\"").Append(WebUtility.HtmlEncode(run.Link)).Append("\">");
                    if(run.Bold)html.Append("<strong>");
                    if(run.Italic)html.Append("<em>");
                    if(run.Underline)html.Append("<u>");
                    html.Append(WebUtility.HtmlEncode(text[a..b]).Replace("\n","<br>").Replace("\t","&#9;"));
                    if(run.Underline)html.Append("</u>");
                    if(run.Italic)html.Append("</em>");
                    if(run.Bold)html.Append("</strong>");
                    if(run.Link is not null)html.Append("</a>");
                }
                html.Append("</").Append(tag).Append('>');
                previous=block;
            }
            if(list is not null)html.Append("</").Append(list).Append('>');
            if(previous?.Table is not null)html.Append("</td></tr></table>");
        }
        return new(plain.ToString(),html.ToString());
    }
}
