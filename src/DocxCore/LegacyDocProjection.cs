using System.IO.Compression;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    internal sealed record Projected(byte[] Package,string[] Limitations);
    internal static Projected Project(Source source,Action check)=>new Projection(source,check).Build();

    sealed partial class Projection(Source source,Action check)
    {
        static readonly XNamespace W=DocumentInspector.W,R=DocumentInspector.R;
        static readonly XNamespace A="http://schemas.openxmlformats.org/drawingml/2006/main";
        static readonly XNamespace WP="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        static readonly XNamespace Pic="http://schemas.openxmlformats.org/drawingml/2006/picture";
        static readonly XNamespace Rel="http://schemas.openxmlformats.org/package/2006/relationships";
        static readonly XNamespace Ct="http://schemas.openxmlformats.org/package/2006/content-types";
        readonly List<(string Name,string Type,byte[] Bytes)> parts=[];
        readonly XElement relationships=new(Rel+"Relationships");
        readonly XElement rootRelationships=new(Rel+"Relationships");
        readonly HashSet<string> limitations=new(StringComparer.Ordinal);
        readonly Dictionary<int,List<XElement>> marks=[];
        readonly Properties empty=new();
        byte[]? data;
        Style?[] styles=[];
        string[] fonts=[];
        Section[] sections=[];
        FormatRun[] paragraphs=[],characters=[];
        int regions,sectionIndex;
        readonly Dictionary<(int Style,int Kind),Properties> resolvedStyles=[];
        readonly Dictionary<(ushort Prm,int Kind),Properties> pieceStyles=[];

        internal Projected Build()
        {
            byte[] Data()=>data??=source.Streams("Data");
            paragraphs=ReadFormat(source,true,Data,check);
            characters=ReadFormat(source,false,Data,check);
            fonts=ReadFonts(source);
            styles=ReadStyles(source,check);
            sections=ReadSections(source);
            ReadTextBoxes();
            ReadDrawingAnchors();
            WriteStyles();
            ReadLists();
            ReadBookmarks();
            ReadMetadata();
            ReadNotes();
            ReadHeaders();
            if(source.Pair(4).Length!=0||StoryLength(92)!=0)limitations.Add("comments");
            var body=Node("body");
            WriteStory(body,0,source.BodyLength,true);
            if(textBoxes.Keys.Any(shape=>!projectedTextBoxes.Contains(shape)))limitations.Add("textboxes");
            body.Add(SectionProperties(sections[^1]));
            AddXml("word/document.xml","application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml",
                new XElement(W+"document",new XAttribute(XNamespace.Xmlns+"w",W),new XAttribute(XNamespace.Xmlns+"r",R),body));
            Relationship(rootRelationships,"rIdDocument",R.NamespaceName+"/officeDocument","word/document.xml");
            var types=new XElement(Ct+"Types",
                new XElement(Ct+"Default",new XAttribute("Extension","rels"),
                    new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")));
            foreach(var part in parts)
                types.Add(new XElement(Ct+"Override",new XAttribute("PartName","/"+part.Name),new XAttribute("ContentType",part.Type)));
            using var buffer=new MemoryStream();
            using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,leaveOpen:true))
            {
                foreach(var part in parts) Write(part.Name,part.Bytes);
                Write("[Content_Types].xml",Xml(types));
                Write("_rels/.rels",Xml(rootRelationships));
                if(relationships.HasElements)Write("word/_rels/document.xml.rels",Xml(relationships));
                foreach(var (story,rel) in storyRelationships)if(rel.HasElements)
                    Write($"word/_rels/{story}.rels",Xml(rel));

                void Write(string name,byte[] bytes)
                {
                    check();
                    using var output=zip.CreateEntry(name,CompressionLevel.NoCompression).Open();
                    output.Write(bytes);
                }
            }
            return new(buffer.ToArray(),limitations.Order(StringComparer.Ordinal).ToArray());
        }

        void WriteStory(XElement container,int start,int end,bool main,bool referenceMark=false)
        {
            if(start<0||end<start||end>source.Text.Length)throw Invalid();
            var rows=new List<(List<XElement> Cells,Properties Style)>();
            var cells=new List<XElement>();
            var cell=new List<XElement>();
            var fields=new Stack<bool>();
            for(int from=start;from<end;)
            {
                Tick();
                int to=from;
                while(to<end && source.Text[to] is not ('\r' or '\a') &&
                    !(main&&sectionIndex<sections.Length-1&&to+1==sections[sectionIndex].End))to++;
                if(to<end)to++;
                var mark=Position(to-1);
                var paragraph=FindFormat(paragraphs,mark.File);
                var paragraphFormat=(paragraph?.Values??empty).Over(PieceProperties(mark.Piece.Modification,1));
                int style=paragraphFormat.UShort(0x4600,paragraph?.Style??0);
                var p=ResolveStyle(style,1).Over(paragraphFormat);
                bool inTable=p.Byte(0x2416)!=0, rowEnd=p.Byte(0x2417)!=0;
                int depth=p.Long(0x6649,inTable?1:0);
                if(depth>1)limitations.Add("nested-tables");
                bool sectionEnd=main&&sectionIndex<sections.Length-1&&sections[sectionIndex].End<=to;
                var published=Paragraph(from,to,p,style,
                    sectionEnd?SectionProperties(sections[sectionIndex]):null,main,referenceMark&&from==start,fields);
                if(inTable)
                {
                    if(rowEnd)
                    {
                        if(cell.Count>0){cells.Add(Node("tc",cell.ToArray()));cell.Clear();}
                        if(cells.Count>0){rows.Add((cells,p));cells=[];}
                    }
                    else
                    {
                        cell.Add(published);
                        if(source.Text[to-1]=='\a'){cells.Add(Node("tc",cell.ToArray()));cell.Clear();}
                    }
                }
                else
                {
                    FlushTable();
                    container.Add(published);
                }
                if(sectionEnd)sectionIndex++;
                from=to;
            }
            FlushTable();
            if(fields.Count!=0)throw Invalid();
            if(!container.HasElements)container.Add(Node("p"));

            void FlushTable()
            {
                if(cell.Count>0){cells.Add(Node("tc",cell.ToArray()));cell.Clear();}
                if(cells.Count>0){rows.Add((cells,empty));cells=[];limitations.Add("table-row-boundaries");}
                if(rows.Count==0)return;
                WriteTable(container,rows);
                rows.Clear();
            }
        }

        XElement Paragraph(int from,int to,Properties p,int styleId,XElement? section,bool main,bool referenceMark,Stack<bool> fields)
        {
            var paragraph=Node("p",ParagraphProperties(p,styleId,section));
            if(referenceMark&&noteMarker is {} marker)paragraph.Add(Node("r",Node(marker)));
            var buffer=new StringBuilder();
            FormatRun? prior=null;
            Piece? priorPiece=null;
            Properties current=empty;
            bool emittedReference=false;
            XElement? link=null;
            int linkEnd=-1;
            for(int cp=from;cp<to;cp++)
            {
                if((cp&4095)==0)check();
                char c=source.Text[cp];
                var position=Position(cp);
                var run=FindFormat(characters,position.File);
                if(!ReferenceEquals(prior,run)||!ReferenceEquals(priorPiece,position.Piece))
                {
                    Flush();
                    prior=run;
                    priorPiece=position.Piece;
                    current=(run?.Values??empty).Over(PieceProperties(position.Piece.Modification,2));
                }
                if(main&&marks.TryGetValue(cp,out var at))
                {
                    Flush();
                    foreach(var item in at)paragraph.Add(new XElement(item));
                }
                if(cp==linkEnd)
                {
                    Flush();
                    link=null;
                    linkEnd=-1;
                    continue;
                }
                if(main&&c=='\x13'&&link is null&&fields.Count==0&&TryInlineDrawingGroup(cp,to,out var group,out int groupEnd))
                {
                    Flush();
                    paragraph.Add(Node("r",RunProperties(styleId,current),group));
                    cp=groupEnd;
                    continue;
                }
                if(c=='\x13'&&link is null&&fields.Count==0&&TryLink(cp,to,out var hyperlink,out int start,out int end))
                {
                    Flush();
                    paragraph.Add(hyperlink);
                    link=hyperlink;
                    linkEnd=end;
                    cp=start;
                    continue;
                }
                if(c is '\x13' or '\x14' or '\x15')
                {
                    Flush();
                    string role;
                    if(c=='\x13')
                    {
                        if(fields.Count>=64)throw Invalid();
                        fields.Push(false);role="begin";
                    }
                    else
                    {
                        if(!fields.TryPop(out bool beganResult)||c=='\x14'&&beganResult)throw Invalid();
                        role=c=='\x14'?"separate":"end";
                        if(c=='\x14')fields.Push(true);
                    }
                    paragraph.Add(Node("r",Node("fldChar",Attr("fldCharType",role))));
                    continue;
                }
                if(c is '\r' or '\a')continue;
                if(c=='\f'&&section is not null&&cp+1==sections[sectionIndex].End)continue;
                if(c is '\t' or '\v' or '\n' or '\f' or '\x0e' or '\x01' or '\x02' or '\x08')
                {
                    Flush();
                    XElement? item=c switch
                    {
                        '\t'=>Node("tab"), '\v' or '\n'=>Node("br"),
                        '\f'=>Node("br",Attr("type","page")),
                        '\x0e'=>Node("br",Attr("type",sections[sectionIndex].Values.Short(0x500b)==0?"page":"column")),
                        '\x01'=>Picture(current),
                        '\x08'=>FloatingPicture(cp,current),
                        '\x02' when main&&noteReferences.TryGetValue(cp,out var note)=>Node(note.Kind+"Reference",Attr("id",note.Id)),
                        _=>null
                    };
                    if(c=='\x02'&&!main&&referenceMark&&!emittedReference){emittedReference=true;continue;}
                    if(item is null)
                        limitations.Add(c=='\x08'?"floating-drawings":c=='\x02'?"note-anchor":"embedded-object");
                    else (link??paragraph).Add(Node("r",RunProperties(styleId,current),item));
                    Tick();
                    continue;
                }
                if(c=='\x1e')c='‑';
                if(c=='\x1f')c='\u00ad';
                if(char.IsHighSurrogate(c)&&cp+1<to&&char.IsLowSurrogate(source.Text[cp+1]))
                    buffer.Append(c).Append(source.Text[++cp]);
                else if(!char.IsControl(c)&&XmlConvert.IsXmlChar(c))buffer.Append(c);
            }
            Flush();
            // Paragraph-spanning fields are legal; the shared reader still sees their stored components.
            if(main&&to==source.BodyLength&&marks.TryGetValue(to,out var final))
                foreach(var item in final)paragraph.Add(new XElement(item));
            return paragraph;

            void Flush()
            {
                if(buffer.Length==0)return;
                Tick();
                string name=fields.TryPeek(out bool result)&&!result?"instrText":"t";
                (link??paragraph).Add(Node("r",RunProperties(styleId,current),
                    Node(name,new XAttribute(XNamespace.Xml+"space","preserve"),buffer.ToString())));
                buffer.Clear();
            }
        }

        XElement? ParagraphProperties(Properties p,int styleId,XElement? section)
        {
            var e=Node("pPr");
            if(styleId>0&&styleId<styles.Length&&styles[styleId]?.Kind==1)e.Add(Value("pStyle","DocStyle"+styleId));
            if(p.Byte(0x2405)!=0)e.Add(Value("keepLines","1"));
            if(p.Byte(0x2406)!=0)e.Add(Value("keepNext","1"));
            if(p.Byte(0x2407)!=0)e.Add(Value("pageBreakBefore","1"));
            if(p.Has(0xc60d))AddTabs(e,p.Get(0xc60d));
            var spacing=Node("spacing");
            if(p.Has(0xa413))spacing.Add(Attr("before",p.UShort(0xa413)));
            if(p.Has(0xa414))spacing.Add(Attr("after",p.UShort(0xa414)));
            if(p.Get(0x6412) is {Length:4} line)
            {
                int height=I16(line);
                if(height!=0)spacing.Add(Attr("line",Math.Abs(height)),Attr("lineRule",I16(line[2..])!=0?"auto":height<0?"exact":"atLeast"));
            }
            if(spacing.HasAttributes)e.Add(spacing);
            var ind=Node("ind");
            Indent("left",0x845e,0x840f);Indent("right",0x845d,0x840e);
            int first=p.Short(0x8460,p.Short(0x8411));
            if(first!=0)ind.Add(Attr(first<0?"hanging":"firstLine",Math.Abs(first)));
            if(ind.HasAttributes)e.Add(ind);
            int alignment=p.Byte(0x2461,p.Byte(0x2403,-1));
            if(alignment is >=0 and <=4)e.Add(Value("jc",new[]{"left","center","right","both","distribute"}[alignment]));
            if(p.Byte(0x2640,9)<9)e.Add(Value("outlineLvl",p.Byte(0x2640)));
            if(p.Short(0x460b)>0)ApplyList(e,p);
            if(section is not null)e.Add(section);
            return e.HasElements?e:null;

            void Indent(string name,int modern,int old)
            {
                if(p.Has(modern)||p.Has(old))ind.Add(Attr(name,p.Short(modern,p.Short(old))));
            }
        }

        static void AddTabs(XElement e,ReadOnlySpan<byte> operand)
        {
            if(operand.IsEmpty)throw Invalid();
            int deleted=operand[0], additions=1+2*deleted;
            if(additions>=operand.Length)throw Invalid();
            int count=operand[additions];
            if(operand.Length!=additions+1+3*count)throw Invalid();
            var tabs=Node("tabs");
            for(int i=0;i<deleted;i++)tabs.Add(Node("tab",Attr("val","clear"),Attr("pos",I16(operand[(1+2*i)..]))));
            int positions=additions+1;
            for(int i=0;i<count;i++)
            {
                int type=operand[positions+2*count+i]&7,leader=(operand[positions+2*count+i]>>3)&7;
                int position=I16(operand[(positions+2*i)..]);
                if(position<0||type>4)continue;
                tabs.Add(Node("tab",Attr("val",new[]{"left","center","right","decimal","bar"}[type]),Attr("pos",position),
                    leader is >=1 and <=5?Attr("leader",new[]{"none","dot","hyphen","underscore","heavy","middleDot"}[leader]):null));
            }
            if(tabs.HasElements)e.Add(tabs);
        }

        XElement? RunProperties(int paragraphStyle,Properties run)
        {
            var c=ResolveStyle(paragraphStyle,2).Over(ResolveStyle(run.UShort(0x4a30,4095),2)).Over(run);
            var e=Node("rPr");
            int ascii=c.UShort(0x4a4f,c.UShort(0x4a51,DefaultFont())), high=c.UShort(0x4a51,ascii);
            if(Font(ascii) is {} font)e.Add(Node("rFonts",Attr("ascii",font),Attr("hAnsi",Font(high)??font)));
            Boolean(0x0835,"b");Boolean(0x0836,"i");Boolean(0x0837,"strike");Boolean(0x083a,"smallCaps");
            Boolean(0x083b,"caps");Boolean(0x083c,"vanish");
            if(c.Has(0x6870)&&c.Get(0x6870) is [var r,var g,var b,0])e.Add(Value("color",$"{r:X2}{g:X2}{b:X2}"));
            else if(c.Byte(0x2a42) is >=1 and <=16 and var index)
                e.Add(Value("color",new[]{"000000","0000FF","00FFFF","00FF00","FF00FF","FF0000","FFFF00","FFFFFF","000080",
                    "008080","008000","800080","800000","808000","808080","C0C0C0"}[index-1]));
            if(c.UShort(0x4a43) is >=2 and <=400 and var size)e.Add(Value("sz",size));
            int position=c.Short(0x4845);
            if(position!=0)e.Add(Value("position",position));
            if(c.Has(0x2a3e))
            {
                int kind=c.Byte(0x2a3e);
                e.Add(Value("u",kind switch {0=>"none",3=>"double",4=>"dotted",6=>"thick",7=>"dash",11=>"wave",_=>"single"}));
            }
            int shift=c.Byte(0x2a48);
            if(shift is 1 or 2)e.Add(Value("vertAlign",shift==1?"superscript":"subscript"));
            int language=c.UShort(0x4873,c.UShort(0x486d));
            if(language>=1024)
            {
                try
                {
                    string tag=CultureInfo.GetCultureInfo(language).Name;
                    if(tag.Length!=0)e.Add(Value("lang",tag));
                }
                catch(CultureNotFoundException){ }
            }
            return e.HasElements?e:null;

            void Boolean(int code,string name)
            {
                if(c.Has(code))e.Add(Value(name,c.Toggle(code)?"1":"0"));
            }
        }

        int DefaultFont()
        {
            var stsh=source.Pair(1);
            return stsh.Length>=16?U16(stsh[14..]):0;
        }

        string? Font(int i)=>i>=0&&i<fonts.Length&&fonts[i].Length is >0 and <=128?Clean(fonts[i]):null;

        Properties ResolveStyle(int index,int kind,int depth=0)
        {
            if(index>=styles.Length||index<0||styles[index] is not {} style)return empty;
            if(resolvedStyles.TryGetValue((index,kind),out var cache))return cache;
            if(depth>=64)throw Invalid();
            var basis=ResolveStyle(style.Parent,kind,depth+1);
            return resolvedStyles[(index,kind)]=basis.Over(kind==1?style.Paragraph:style.Character);
        }

        Properties PieceProperties(ushort prm,int kind)
        {
            if(prm==0)return empty;
            if(pieceStyles.TryGetValue((prm,kind),out var known))return known;
            var result=new Properties();
            if((prm&1)!=0)
            {
                int index=prm>>1;
                if(index>=source.PieceProperties.Length)throw Invalid();
                result.Add(source.PieceProperties[index]);
            }
            else
            {
                int sprm=((prm>>1)&127) switch
                {
                    0x05=>0x2461,0x07=>0x2405,0x08=>0x2406,0x09=>0x2407,0x0c=>0x260a,
                    0x18=>0x2416,0x19=>0x2417,0x4b=>0x080a,
                    0x55=>0x0835,0x56=>0x0836,0x57=>0x0837,0x5a=>0x083a,0x5b=>0x083b,
                    0x5c=>0x083c,0x5e=>0x2a3e,0x62=>0x2a42,0x68=>0x2a48,0x75=>0x0855,
                    0x76=>0x0856,0x78=>0x2640,_=>0
                };
                if(sprm!=0)result.AddByte(sprm,(byte)(prm>>8));
                else limitations.Add("piece-properties");
            }
            return pieceStyles[(prm,kind)]=result.ForGroup(kind);
        }

        void WriteStyles()
        {
            var sheet=Node("styles");
            for(int i=0;i<styles.Length;i++)
            {
                if(styles[i] is not {Kind:1} style)continue;
                var entry=Node("style",Attr("type","paragraph"),Attr("styleId","DocStyle"+i),Value("name",Clean(style.Name)));
                if(i==0)entry.Add(Attr("default","1"));
                if(i is >=1 and <=9)entry.Add(Node("pPr",Value("outlineLvl",i-1)));
                sheet.Add(entry);
            }
            if(sheet.HasElements)AddWordPart("styles.xml","styles",sheet);
        }

        XElement SectionProperties(Section section)
        {
            var s=section.Values;
            int width=s.UShort(0xb01f,12240),height=s.UShort(0xb020,15840);
            if(width is <144 or >31680 || height is <144 or >31680)throw Invalid();
            var properties=Node("sectPr");
            if(headerReferences.TryGetValue(sectionIndex,out var refs))
                foreach(var reference in refs)properties.Add(new XElement(reference));
            if(sectionIndex>0)
            {
                // SBkc terminates its binary section. WordprocessingML describes the start of the following one.
                int boundary=sections[sectionIndex-1].Values.Byte(0x3009,2);
                properties.Add(Value("type",boundary switch {0=>"continuous",1=>"nextColumn",3=>"evenPage",4=>"oddPage",_=>"nextPage"}));
            }
            properties.Add(Node("pgSz",Attr("w",width),Attr("h",height),
                s.Byte(0x301d)==2||width>height?Attr("orient","landscape"):null));
            properties.Add(Node("pgMar",Attr("left",s.UShort(0xb021,1440)),Attr("right",s.UShort(0xb022,1440)),
                Attr("top",Math.Abs(s.Short(0x9023,1440))),Attr("bottom",Math.Abs(s.Short(0x9024,1440))),
                Attr("header",s.UShort(0xb017,720)),Attr("footer",s.UShort(0xb018,720)),Attr("gutter",s.UShort(0xb025))));
            if(s.Short(0x500b)>0)properties.Add(Node("cols",Attr("num",s.Short(0x500b)+1),Attr("space",s.UShort(0x900c,720))));
            byte pageFormat=(byte)s.Byte(0x300e);
            bool restart=s.Byte(0x3011)!=0;
            string? numberFormat=pageFormat switch
            {
                0=>"decimal",1=>"upperRoman",2=>"lowerRoman",3=>"upperLetter",4=>"lowerLetter",_=>null
            };
            int firstNumber=s.Long(0x7044,s.UShort(0x501c));
            if(numberFormat is null||restart&&firstNumber is <0 or >32767)limitations.Add("page-numbering");
            else if(restart||pageFormat!=0)
                properties.Add(Node("pgNumType",Attr("fmt",numberFormat),restart?Attr("start",firstNumber):null));
            if(s.Byte(0x300a)!=0)properties.Add(Node("titlePg"));
            return properties;
        }

        (int File,Piece Piece) Position(int cp)
        {
            int lo=0,hi=source.Pieces.Length-1;
            while(lo<=hi)
            {
                int mid=(lo+hi)/2;
                var p=source.Pieces[mid];
                if(cp<p.Start)hi=mid-1;
                else if(cp>=p.End)lo=mid+1;
                else return (p.FileStart+(cp-p.Start)*p.Stride,p);
            }
            throw Invalid();
        }

        void Tick()
        {
            if((regions++&127)==0)check();
            if(regions>MaxStructure*3)throw new Refused("DOC_BINARY_LIMIT");
        }

        int StoryLength(int offset)=>I32(source.Word.AsSpan(offset,4));
        static XElement Node(string name,params object?[] contents)=>new(W+name,contents);
        static XAttribute Attr(string name,object value)=>new(W+name,value);
        static XElement Value(string name,object value)=>Node(name,Attr("val",value));
        static string Clean(string value)=>new(value.Where(c=>XmlConvert.IsXmlChar(c)&&!char.IsControl(c)).ToArray());
        static byte[] Xml(XElement value)=>Encoding.UTF8.GetBytes(value.ToString(SaveOptions.DisableFormatting));
        void AddXml(string name,string type,XElement value)=>parts.Add((name,type,Xml(value)));
        static void Relationship(XElement set,string id,string type,string path)=>
            set.Add(new XElement(Rel+"Relationship",new XAttribute("Id",id),new XAttribute("Type",type),new XAttribute("Target",path)));
        string AddWordPart(string name,string kind,XElement content)
        {
            string id="rIdPart"+(parts.Count+1);
            Relationship(relationships,id,R.NamespaceName+"/"+kind,name);
            AddXml("word/"+name,"application/vnd.openxmlformats-officedocument.wordprocessingml."+kind+"+xml",content);
            return id;
        }
    }
}
