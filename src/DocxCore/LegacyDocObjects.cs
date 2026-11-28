using System.Text;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Globalization;
using System.Xml.Linq;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    sealed partial class Projection
    {
        readonly Dictionary<int,List<XElement>> headerReferences=[];
        readonly Dictionary<int,(string Kind,int Id)> noteReferences=[];
        readonly Dictionary<string,XElement> storyRelationships=new(StringComparer.Ordinal);
        readonly HashSet<int> listIds=[];
        string? storyPart,noteMarker;
        int pictures;
        int links;

        bool TryLink(int cp,int limit,out XElement link,out int separator,out int end)
        {
            link=Node("hyperlink");
            separator=-1;end=-1;
            var text=source.Text.AsSpan(cp+1,Math.Min(limit-cp-1,4096));
            int middle=text.IndexOf('\x14');
            if(middle<0)return false;
            var instruction=text[..middle].Trim();
            int finish=text[(middle+1)..].IndexOf('\x15');
            if(finish<0||text[(middle+1)..(middle+1+finish)].IndexOfAny('\x13','\x14')>=0
                || !instruction.StartsWith("HYPERLINK ",StringComparison.OrdinalIgnoreCase))return false;
            instruction=instruction[10..].Trim();
            bool anchor=instruction.StartsWith("\\l ",StringComparison.OrdinalIgnoreCase);
            if(anchor)instruction=instruction[3..].TrimStart();
            if(instruction.Length<3||instruction[0]!='"')return false;
            int closing=instruction[1..].IndexOf('"');
            if(closing<=0)return false;
            string target=instruction.Slice(1,closing).ToString();
            if(anchor)
            {
                if(target.Length>128||target.Any(char.IsControl))return false;
                link.Add(Attr("anchor",target));
            }
            else
            {
                if(!Uri.TryCreate(target,UriKind.Absolute,out var uri)||
                    uri.Scheme is not ("https" or "http" or "mailto")||
                    (uri.Scheme!="mailto"&&uri.UserInfo.Length!=0)||
                    Uri.UnescapeDataString(target).Any(char.IsControl))return false;
                if(++links>512)throw new Refused("DOC_BINARY_LIMIT");
                string id="rIdDocLink"+links;
                XElement rel=StoryRelationships();
                Relationship(rel,id,R.NamespaceName+"/hyperlink",uri.AbsoluteUri);
                rel.Elements().Last().Add(new XAttribute("TargetMode","External"));
                link.Add(new XAttribute(R+"id",id));
            }
            separator=cp+1+middle;
            end=separator+1+finish;
            return true;
        }

        XElement StoryRelationships()
        {
            if(storyPart is not {} story)return relationships;
            if(!storyRelationships.TryGetValue(story,out var rel))
                storyRelationships.Add(story,rel=new XElement(Rel+"Relationships"));
            return rel;
        }

        XElement? Picture(Properties? props)
        {
            if(props is null||!props.Has(0x6a03)||props.Toggle(0x0806))return null;
            var stream=data??=source.Streams("Data");
            int offset=props.Long(0x6a03);
            // This method is called for U+0001 only. Its pointer can address a stored PICF preview
            // in Data. The object storage pointer lives on the separate U+0014 character.
            bool embedded=props.Toggle(0x0856)||props.Toggle(0x080a);
            if(embedded&&(offset<0||offset>stream.Length-68))return null;
            var head=Slice(stream,offset,68);
            if(U16(head[4..])!=68 || U16(head[6..])!=0x64)return null; // Embedded shape. Never resolve a linked filename.
            var picture=Slice(stream,offset,I32(head));
            int width=I16(head[28..])*U16(head[32..])/1000,height=I16(head[30..])*U16(head[34..])/1000;
            if(width is <15 or >31680||height is <15 or >31680)return null;
            var image=FindBlip(picture[68..]);
            if(image.Bytes is null)limitations.Add("embedded-object-preview");
            return DrawPicture(image,width,height,new XElement(WP+"inline"));
        }

        XElement DrawPicture((byte[]? Bytes,string Extension) image,int width,int height,XElement position)
        {
            byte[]? bytes=image.Bytes is {} png&&image.Extension=="png"?InterlacedPng.Normalize(png,check):image.Bytes;
            if(bytes is null)limitations.Add("drawing-preview");
            if(++pictures>256)throw new Refused("DOC_BINARY_LIMIT");
            string id="rIdImage"+pictures,name="media/docImage"+pictures+"."+image.Extension;
            if(bytes is not null)
            {
                Relationship(StoryRelationships(),id,R.NamespaceName+"/image",name);
                string mime=image.Extension switch {"png"=>"image/png","jpg"=>"image/jpeg","emf"=>"image/x-emf",_=>"image/x-wmf"};
                parts.Add(("word/"+name,mime,bytes));
            }
            long x=width*635L,y=height*635L;
            var size=new XElement(WP+"extent",new XAttribute("cx",x),new XAttribute("cy",y));
            var vector=new XElement(Pic+"pic",
                new XElement(Pic+"nvPicPr",new XElement(Pic+"cNvPr",new XAttribute("id",pictures),new XAttribute("name","Image "+pictures)),
                    new XElement(Pic+"cNvPicPr")),
                new XElement(Pic+"blipFill",new XElement(A+"blip",bytes is null?null:new XAttribute(R+"embed",id)),
                    new XElement(A+"stretch",new XElement(A+"fillRect"))),
                new XElement(Pic+"spPr",new XElement(A+"xfrm",new XElement(A+"off",new XAttribute("x",0),new XAttribute("y",0)),
                    new XElement(A+"ext",new XAttribute("cx",x),new XAttribute("cy",y))),
                    new XElement(A+"prstGeom",new XAttribute("prst","rect"),new XElement(A+"avLst"))));
            var drawingProperties=new XElement(WP+"docPr",new XAttribute("id",pictures),
                new XAttribute("name",bytes is null?GeometryMarker:"Image "+pictures));
            var graphic=new XElement(A+"graphic",new XElement(A+"graphicData",new XAttribute("uri",Pic.NamespaceName),vector));
            var wrap=position.Elements().LastOrDefault();
            if(wrap is null)position.Add(size);
            else wrap.AddBeforeSelf(size);
            position.Add(drawingProperties,graphic);
            return Node("drawing",position);
        }

        static (byte[]? Bytes,string Extension) FindBlip(ReadOnlySpan<byte> records,int depth=0)
        {
            if(depth>8)throw Invalid();
            int count=0;
            while(records.Length>=8)
            {
                if(++count>256)throw Invalid();
                int header=U16(records),version=header&15,type=U16(records[2..]),length=I32(records[4..]);
                var payload=Slice(records,8,length);
                if(type==0xf007&&payload.Length>=36)
                {
                    var inner=FindBlip(Slice(payload,36+payload[33],payload.Length-36-payload[33]),depth+1);
                    if(inner.Bytes is not null)return inner;
                }
                else if(version==15)
                {
                    var inner=FindBlip(payload,depth+1);
                    if(inner.Bytes is not null)return inner;
                }
                else if(type is 0xf01e or 0xf01d or 0xf02a)
                {
                    foreach(int prefix in new[]{17,33})
                    {
                        if(payload.Length<=prefix)continue;
                        var bytes=payload[prefix..];
                        if(type==0xf01e&&bytes.StartsWith(new byte[]{137,80,78,71,13,10,26,10}))return (bytes.ToArray(),"png");
                        if(type!=0xf01e&&bytes.StartsWith(new byte[]{255,216,255}))return (bytes.ToArray(),"jpg");
                    }
                }
                else if(type is 0xf01a or 0xf01b && Metafile(payload,header>>4,type) is {} vector)
                    return (vector,type==0xf01a?"emf":"wmf");
                records=records[(8+length)..];
            }
            return (null,"");
        }

        static byte[]? Metafile(ReadOnlySpan<byte> payload,int instance,int type)
        {
            int uid=(type,instance) switch
            {
                (0xf01a,0x3d4) or (0xf01b,0x216)=>16,
                (0xf01a,0x3d5) or (0xf01b,0x217)=>32,
                _=>0
            };
            if(uid==0||payload.Length<uid+34)return null;
            var data=payload[uid..];
            int expanded=I32(data),stored=I32(data[28..]);
            if(expanded is <1 or >8*1024*1024||stored!=data.Length-34||data[33]!=0xfe)return null;
            if(data[32]==0xfe)return expanded==stored?data[34..].ToArray():null;
            if(data[32]!=0)return null;
            try
            {
                using var compressed=new MemoryStream(data[34..].ToArray(),false);
                using var inflate=new ZLibStream(compressed,CompressionMode.Decompress);
                var result=new byte[expanded];
                inflate.ReadExactly(result);
                return inflate.ReadByte()==-1?result:null;
            }
            catch(Exception error) when(error is IOException or InvalidDataException){return null;}
        }

        void WriteTable(XElement container,List<(List<XElement> Cells,Properties Style)> rows)
        {
            var grid=rows.SelectMany(r=>Edges(r.Style)).Distinct().Order().ToArray();
            if(grid.Length<2 || grid.Length>64 || rows.Any(r=>Edges(r.Style).Length!=r.Cells.Count+1))
            {
                limitations.Add("table-grid");
                foreach(var row in rows)foreach(var cell in row.Cells)
                    foreach(var paragraph in cell.Elements())container.Add(new XElement(paragraph));
                return;
            }
            bool autoFit=rows.All(row=>row.Style.Byte(0x3615)==1);
            var table=Node("tbl",Node("tblPr",Node("tblW",Attr("type","dxa"),Attr("w",grid[^1]-grid[0])),
                    Node("tblLayout",Attr("type",autoFit?"autofit":"fixed"))),
                Node("tblGrid",grid.Zip(grid.Skip(1),(left,right)=>Node("gridCol",Attr("w",right-left)))));
            for(int rowIndex=0;rowIndex<rows.Count;rowIndex++)
            {
                var row=rows[rowIndex];
                var edges=Edges(row.Style);
                int cellRecords=1+edges.Length*2;
                var line=Node("tr");
                var rowProperties=Node("trPr");
                if(row.Style.Byte(0x3404)!=0)rowProperties.Add(Value("tblHeader","1"));
                if(row.Style.Byte(0x3466)!=0)rowProperties.Add(Value("cantSplit","1"));
                int height=row.Style.Short(0x9407);
                if(height!=0)rowProperties.Add(Node("trHeight",Attr("val",Math.Abs(height)),Attr("hRule",height<0?"exact":"atLeast")));
                if(rowProperties.HasElements)line.Add(rowProperties);
                for(int i=0;i<row.Cells.Count;i++)
                {
                    int start=i,flags=CellFlags(i);
                    if((flags&3)==1)while(i+1<row.Cells.Count&&(CellFlags(i+1)&3)==2)i++;
                    int first=Array.BinarySearch(grid,edges[start]),last=Array.BinarySearch(grid,edges[i+1]);
                    var cellProperties=Node("tcPr",Node("tcW",Attr("type","dxa"),Attr("w",edges[i+1]-edges[start])),
                        last-first>1?Value("gridSpan",last-first):null,
                        (flags&0x60) switch {0x60=>Value("vMerge","restart"),0x20=>Value("vMerge","continue"),_=>null});
                    int vertical=(flags>>7)&3;
                    if(vertical is 1 or 2)cellProperties.Add(Value("vAlign",vertical==1?"center":"bottom"));
                    bool noWrap=(flags&0x2000)!=0;
                    if(row.Style.Get(0xd639) is [var fromCell,var endCell,var wrapping]&&start>=fromCell&&start<endCell)
                        noWrap=wrapping!=0;
                    if(noWrap)cellProperties.Add(Node("noWrap"));
                    var borders=Node("tcBorders");
                    string[] sides=["top","left","bottom","right"];
                    for(int side=0;side<4;side++)
                    {
                        int index=side==3?i:start;
                        var descriptor=CellBorder(index,side);
                        if(!descriptor.IsEmpty&&side is 0 or 2)
                            for(int merged=start+1;merged<=i;merged++)
                                if(!descriptor.SequenceEqual(CellBorder(merged,side)))limitations.Add("merged-cell-borders");
                        int rowSide=side switch
                        {
                            0 when rowIndex>0=>4,2 when rowIndex+1<rows.Count=>4,
                            1 when start>0=>5,3 when i+1<row.Cells.Count=>5,_=>side
                        };
                        if(TableBorder(row.Style,sides[side],descriptor,rowSide,index,side) is {} border)borders.Add(border);
                    }
                    if(borders.HasElements)cellProperties.Add(borders);
                    if(TableFill(row.Style,start) is {} shading)cellProperties.Add(shading);
                    if(TableMargins(row.Style,start,row.Cells.Count,sides) is {} margins)cellProperties.Add(margins);
                    var cell=Node("tc",cellProperties);
                    for(int j=start;j<=i;j++)foreach(var p in row.Cells[j].Elements())cell.Add(new XElement(p));
                    line.Add(cell);
                }
                table.Add(line);

                int CellFlags(int i)
                {
                    var values=row.Style.Get(0xd608);
                    return values.Length>=cellRecords+20*i+2?U16(values[(cellRecords+20*i)..]):0;
                }
                ReadOnlySpan<byte> CellBorder(int i,int side)
                {
                    var values=row.Style.Get(0xd608);
                    int offset=cellRecords+20*i+4+side*4;
                    return values.Length>=offset+4?values.Slice(offset,4):[];
                }
            }
            container.Add(table);

            static int[] Edges(Properties row)
            {
                var operand=row.Get(0xd608);
                if(operand.Length<3||operand[0] is 0 or >63||operand.Length<1+2*(operand[0]+1))return [];
                var result=new int[operand[0]+1];
                for(int i=0;i<result.Length;i++)
                {
                    result[i]=I16(operand[(1+2*i)..]);
                    if(i>0&&result[i]<=result[i-1])return [];
                }
                return result;
            }
        }

        XElement? TableBorder(Properties row,string side,ReadOnlySpan<byte> cell,int rowSide,int cellIndex,int cellSide)
        {
            var modern=row.Get(0xd613);
            var old=row.Get(0xd605);
            var exceptions=row.Get(0xd62f);
            if(exceptions is {Length:11}&&cellIndex>=exceptions[0]&&cellIndex<exceptions[1]&&
                (exceptions[2]&(1<<cellSide))!=0)return ReadBorder(side,exceptions[3..]);
            if(cell.Length==4&&cell[1]!=0&&I32(cell)!=-1)return ReadBorder(side,cell);
            if(modern.Length==48)return ReadBorder(side,modern.Slice(rowSide*8,8));
            return old.Length==24?ReadBorder(side,old.Slice(rowSide*4,4)):null;
        }

        XElement? ReadBorder(string side,ReadOnlySpan<byte> border)
        {
            bool modern=border.Length==8;
            if(I32(border)==-1&&(!modern||I32(border[4..])==-1))return null;
            int kind=border[modern?5:1],size=border[modern?4:0];
            if(kind==0)return null;
            string? stroke=kind switch {1=>"single",3=>"double",6=>"dotted",7=>"dashed",_=>null};
            string? color=modern?ColorRef(border):border[2]<TableColors.Length?TableColors[border[2]]:null;
            if(stroke is null||color is null||(border[modern?6:3]&0x7f)!=0||size>96)
            {
                limitations.Add("table-border");
                return null;
            }
            return Node(side,Attr("val",stroke),Attr("sz",Math.Max(2,size)),Attr("color",color));
        }

        static readonly string[] TableColors=["000000","000000","0000FF","00FFFF","00FF00","FF00FF","FF0000","FFFF00","FFFFFF",
            "000080","008080","008000","800080","800000","808000","808080","C0C0C0"];

        static string? ColorRef(ReadOnlySpan<byte> color)=>I32(color)==unchecked((int)0xff000000)?"000000":
            color[3]==0?$"{color[0]:X2}{color[1]:X2}{color[2]:X2}":null;

        XElement? TableFill(Properties row,int cell)
        {
            int offset=(cell%22)*10;
            var raw=row.Get(cell switch {<22=>0xd670,<44=>0xd671,_=>0xd672});
            var compatible=row.Get(cell switch {<22=>0xd612,<44=>0xd616,_=>0xd60c});
            var shades=raw.Length>=offset+10?raw:compatible;
            if(shades.Length<offset+10)return null;
            var shade=shades.Slice(offset,10);
            int pattern=U16(shade[8..]);
            if(pattern==0xffff) return null; // table style
            var paint=pattern==1?shade:shade[4..];
            if(pattern==0&&I32(paint)==unchecked((int)0xff000000))return null;
            if(pattern is 0 or 1&&ColorRef(paint) is {} color)
                return Node("shd",Attr("val","clear"),Attr("fill",color));
            limitations.Add("table-shading");
            return null;
        }

        XElement? TableMargins(Properties row,int cell,int cells,string[] sides)
        {
            int?[] widths=new int?[sides.Length];
            foreach(var (code,padding) in row.CellPaddings)
            {
                if(padding is not [var start,var end,var mask,var kind,_,_]||mask>15||kind is not (0 or 3)||
                    (code==0xd634?(start!=0||end!=1):(start>=end||end>cells)))
                {
                    limitations.Add("cell-padding");
                    continue;
                }
                if(kind==0||code==0xd632&&(cell<start||cell>=end))continue;
                int width=U16(padding.AsSpan(4));
                if(width>31680)
                {
                    limitations.Add("cell-padding");
                    continue;
                }
                for(int side=0;side<sides.Length;side++)
                    if((mask&(1<<side))!=0)widths[side]=width;
            }
            var margins=Node("tcMar");
            for(int side=0;side<sides.Length;side++)
                if(widths[side] is {} width)margins.Add(Node(sides[side],Attr("type","dxa"),Attr("w",width)));
            return margins.HasElements?margins:null;
        }

        void ReadBookmarks()
        {
            var names=ReadStrings(source.Pair(21));
            if(names.Length==0)return;
            var starts=source.Pair(22);var ends=source.Pair(23);
            int count=PlcCount(starts,4),endCount=PlcCount(ends,0);
            if(count!=names.Length)throw Invalid();
            for(int i=0;i<count;i++)
            {
                int first=I32(starts[(4*i)..]),endIndex=U16(starts[((count+1)*4+i*4)..]);
                if(endIndex>=endCount)throw Invalid();
                int last=I32(ends[(4*endIndex)..]);
                if(first<0||last<first||last>source.BodyLength)throw Invalid();
                string name=Clean(names[i]);
                if(name.Length==0)continue;
                Mark(first,Node("bookmarkStart",Attr("id",i),Attr("name",name)));
                Mark(last,Node("bookmarkEnd",Attr("id",i)));
            }
        }

        void Mark(int position,XElement element)
        {
            if(!marks.TryGetValue(position,out var elements))marks.Add(position,elements=[]);
            elements.Add(element);
        }

        void ReadNotes()
        {
            int footStart=source.BodyLength;
            int endStart=footStart+StoryLength(80)+StoryLength(84)+StoryLength(92);
            Notes("footnote",2,3,footStart,StoryLength(80));
            Notes("endnote",46,47,endStart,StoryLength(96));
        }

        void Notes(string kind,int referencePair,int textPair,int start,int length)
        {
            if(length==0)return;
            var refs=source.Pair(referencePair);var text=source.Pair(textPair);
            int count=PlcCount(refs,2), ranges=PlcCount(text,0);
            if(ranges<count||count>4096)throw Invalid();
            var stories=Node(kind+"s");
            storyPart=kind+"s.xml";
            stories.Add(NoteSeparator(kind,false),NoteSeparator(kind,true));
            noteMarker=kind+"Ref";
            for(int i=0;i<count;i++)
            {
                int anchor=I32(refs[(4*i)..]),from=I32(text[(4*i)..]),to=I32(text[(4*(i+1))..]),id=i+1;
                if(anchor<0||anchor>=source.BodyLength||from<0||to<from||to>length||!noteReferences.TryAdd(anchor,(kind,id)))throw Invalid();
                var story=Node(kind,Attr("id",id));
                WriteStory(story,start+from,start+to,false,true);
                stories.Add(story);
            }
            AddWordPart(storyPart,kind+"s",stories);
            storyPart=null;
            noteMarker=null;
        }

        XElement NoteSeparator(string kind,bool continuation)
        {
            string element=continuation?"continuationSeparator":"separator";
            var separator=Node(kind,Attr("id",continuation?0:-1),Attr("type",element));
            var stories=source.Pair(11);
            int kindOffset=kind=="footnote"?0:3;
            int index=kindOffset+(continuation?1:0);
            if(stories.Length>=4*(index+2))
            {
                int from=I32(stories[(4*index)..]),to=I32(stories[(4*(index+1))..]);
                int length=StoryLength(84),start=source.BodyLength+StoryLength(80);
                if(from<0||to<from||to>length)throw Invalid();
                if(to-from>1)
                {
                    var content=source.Text.AsSpan(start+from,to-from-1);
                    if(content.IndexOfAny('\x03','\x04')<0 && !content.IsWhiteSpace())
                    {
                        WriteStory(separator,start+from,start+to-1,false);
                        return separator;
                    }
                }
            }
            separator.Add(Node("p",Node("r",Node(element))));
            return separator;
        }

        void ReadHeaders()
        {
            int length=StoryLength(84);
            if(length==0)return;
            var hdd=source.Pair(11);
            int stories=PlcCount(hdd,0),start=source.BodyLength+StoryLength(80);
            if(stories<6+sections.Length*6)throw Invalid();
            var docOptions=source.Pair(31);
            bool even=!docOptions.IsEmpty&&(docOptions[0]&1)!=0;
            for(int section=0;section<sections.Length;section++)
            {
                for(int index=0;index<6;index++)
                {
                    int slot=6+section*6+index;
                    int from=I32(hdd[(slot*4)..]),to=I32(hdd[((slot+1)*4)..]);
                    if(from<0||to<from||to>length)throw Invalid();
                    if(from==to)continue;
                    string kind=index is 0 or 1 or 4?"header":"footer";
                    string type=index is 0 or 2?"even":index is 4 or 5?"first":"default";
                    storyPart=kind+"Doc"+slot+".xml";
                    var story=Node(kind=="header"?"hdr":"ftr");
                    WriteStory(story,start+from,start+to-1,false); // Ignore the guard paragraph.
                    string reference=AddWordPart(storyPart,kind,story);
                    if(!headerReferences.TryGetValue(section,out var refs))headerReferences.Add(section,refs=[]);
                    refs.Add(Node(kind+"Reference",Attr("type",type),new XAttribute(R+"id",reference)));
                }
            }
            storyPart=null;
            if(even)AddWordPart("settings.xml","settings",Node("settings",Node("evenAndOddHeaders")));
        }

        void ReadMetadata()
        {
            var entries=ReadStrings(source.Pair(32));
            XNamespace cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
            XNamespace dc="http://purl.org/dc/elements/1.1/";
            var core=new XElement(cp+"coreProperties");
            var summary=source.Streams("\u0005SummaryInformation");
            foreach(var (index,id,name) in new[]{(2,2,dc+"title"),(3,3,dc+"subject"),(6,4,dc+"creator"),
                (4,5,cp+"keywords"),(-1,6,dc+"description"),(7,8,cp+"lastModifiedBy")})
            {
                string? value=SummaryString(summary,id)??(index>=0&&index<entries.Length?entries[index]:null);
                if(value is {Length:>0 and <=4096})core.Add(new XElement(name,Clean(value)));
            }
            XNamespace dcterms="http://purl.org/dc/terms/";
            XNamespace xsi="http://www.w3.org/2001/XMLSchema-instance";
            foreach(var (id,name) in new[]{(12,"created"),(13,"modified")})
            {
                var record=SummaryProperty(summary,id);
                if(record.Length<12||I32(record)!=64)continue;
                long fileTime=BinaryPrimitives.ReadInt64LittleEndian(record[4..]);
                if(fileTime<116444736000000000||fileTime>2650467743999999999)continue;
                string date=DateTime.FromFileTimeUtc(fileTime).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
                core.Add(new XElement(dcterms+name,new XAttribute(XNamespace.Xmlns+"dcterms",dcterms),
                    new XAttribute(xsi+"type","dcterms:W3CDTF"),date));
            }
            if(core.HasElements)
            {
                AddXml("docProps/core.xml","application/vnd.openxmlformats-package.core-properties+xml",core);
                Relationship(rootRelationships,"rIdCore","http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties","docProps/core.xml");
            }
        }

        static string? SummaryString(ReadOnlySpan<byte> bytes,int property)
        {
            var record=SummaryProperty(bytes,property);
            if(record.IsEmpty)return null;
            int type=I32(record),length=I32(record[4..]);
            if(length is <1 or >4097)return null;
            if(type==31&&length<=(record.Length-8)/2)return Encoding.Unicode.GetString(record.Slice(8,(length-1)*2));
            if(type!=30||length>record.Length-8)return null;
            var encoding=SummaryProperty(bytes,1);
            int codepage=encoding.Length>=6&&I32(encoding)==2?U16(encoding[4..]):1252;
            if(codepage==65001)return Encoding.UTF8.GetString(record.Slice(8,length-1));
            if(codepage!=1252)return null;
            var value=new StringBuilder(length-1);
            foreach(byte b in record.Slice(8,length-1))value.Append(b is >=0x80 and <0xa0?CompressedExceptions[b-0x80]:(char)b);
            return value.ToString();
        }

        static ReadOnlySpan<byte> SummaryProperty(ReadOnlySpan<byte> bytes,int property)
        {
            if(bytes.Length<48||U16(bytes)!=0xfffe||I32(bytes[24..])!=1)return [];
            int section=I32(bytes[44..]);
            if(section<48||section>bytes.Length-8)return [];
            int size=I32(bytes[section..]),count=I32(bytes[(section+4)..]);
            if(size<8||size>bytes.Length-section||count is <0 or >256||8+count*8>size)return [];
            var block=bytes.Slice(section,size);
            for(int i=0;i<count;i++)
            {
                if(I32(block[(8+i*8)..])!=property)continue;
                int offset=I32(block[(12+i*8)..]);
                if(offset<8+count*8||offset>block.Length-8)return [];
                int end=block.Length;
                for(int j=0;j<count;j++)
                {
                    int next=I32(block[(12+j*8)..]);
                    if(next>offset&&next<end)end=next;
                }
                return end-offset>=8?block[offset..end]:[];
            }
            return [];
        }

        static string[] ReadStrings(ReadOnlySpan<byte> table)
        {
            if(table.IsEmpty)return [];
            if(table.Length<6||U16(table)!=0xffff)throw Invalid();
            int count=U16(table[2..]),extra=U16(table[4..]);table=table[6..];
            if(count>4096)throw Invalid();
            var result=new string[count];
            for(int i=0;i<count;i++)
            {
                int length=U16(Slice(table,0,2));
                if(length==0xffff)length=0;
                result[i]=Encoding.Unicode.GetString(Slice(table,2,length*2));
                table=Slice(table,2+length*2+extra,table.Length-2-length*2-extra);
            }
            return result;
        }
    }
}
