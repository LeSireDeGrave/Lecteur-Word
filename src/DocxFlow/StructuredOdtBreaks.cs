using System.Globalization;
using System.Xml.Linq;

namespace LecteurWord.Flow;

internal sealed partial class StructuredPublication
{
    internal sealed class OdtBreakFlow
    {
        internal int Pending;
        internal bool Started;
    }

    readonly Dictionary<string,XElement> odtStylesByName=new(StringComparer.Ordinal);
    HashSet<string>? compactOdtBlanks;

    bool CompactOdtBlank(string id)
    {
        // The compositor retained these empty source paragraphs at the manual boundary with no layout height.
        compactOdtBlanks??=snapshot.Composition.Pages.SelectMany(page=>page.Lines)
            .Where(line=>line.Height==0&&!line.HasExplicitPageBreak)
            .Select(line=>line.ParagraphId).ToHashSet(StringComparer.Ordinal);
        return compactOdtBlanks.Contains(id);
    }

    XElement[] BuildOdtParagraphs(string id,LayoutParagraph? paragraph,OdtBreakFlow flow)
    {
        var parts=ReadInlines(id);
        var result=new List<XElement>();
        int start=0;
        for(int i=0;i<parts.Length;i++)
        {
            if(parts[i].Field!="BREAK")continue;
            if(i>start)Append(parts[start..i],start>0,true,false);
            else if(i==0&&OdtMasterFor(id) is not null)Append([],false,true,true);
            flow.Pending++;
            start=i+1;
        }
        if(start<parts.Length||start==0)
            Append(parts[start..],start>0,false,parts.Length==0&&CompactOdtBlank(id));
        Represent(id,PublicationRepresentation.Compatible);
        return result.ToArray();

        void Append(Inline[] segment,bool continuation,bool splitAfter,bool compact)
        {
            var block=BuildParagraph(id,paragraph,segment,continuation,splitAfter,compact);
            var first=block.Name==Text+"section"?block.Elements().First():block;
            PlaceOdtBreaks(flow,result,first,Text+"style-name","paragraph");
            result.Add(block);
        }
    }

    void PlaceOdtBreaks(OdtBreakFlow flow,List<XElement> output,XElement block,XName styleName,string family)
    {
        if(flow.Pending>0)
        {
            if(!flow.Started)output.Add(OdtPageCarrier(false));
            for(int i=1;i<flow.Pending;i++)
            {
                token.ThrowIfCancellationRequested();
                output.Add(OdtPageCarrier(true));
            }
            string? name=(string?)block.Attribute(styleName);
            var prior=name is not null?odtStylesByName.GetValueOrDefault(name):null;
            var properties=prior?.Element(Style+(family+"-properties")) is {} existing?new XElement(existing):
                new XElement(Style+(family+"-properties"));
            properties.SetAttributeValue(Fo+"break-before","page");
            var textProperties=prior?.Element(Style+"text-properties");
            block.SetAttributeValue(styleName,Register(family,properties,(string?)prior?.Attribute(Style+"master-page-name"),
                (string?)prior?.Attribute(Style+"parent-style-name"),textProperties is null?null:new XElement(textProperties)));
            flow.Pending=0;
        }
        flow.Started=true;
    }

    XElement OdtPageCarrier(bool pageBefore)
    {
        // A page with no following block, or between two explicit breaks, needs one editable ODF block.
        var properties=new XElement(Style+"paragraph-properties",new XAttribute(Fo+"line-height","0.05pt"),
            new XAttribute(Fo+"margin-top","0pt"),new XAttribute(Fo+"margin-bottom","0pt"));
        if(pageBefore)properties.SetAttributeValue(Fo+"break-before","page");
        return new XElement(Text+"p",new XAttribute(Text+"style-name",Register("paragraph",properties)));
    }

    void FinishOdtBreaks(OdtBreakFlow flow,List<XElement> output)
    {
        if(flow.Pending==0)return;
        var last=OdtPageCarrier(true);
        PlaceOdtBreaks(flow,output,last,Text+"style-name","paragraph");
        output.Add(last);
    }
}
