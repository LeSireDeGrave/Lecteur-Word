using System.Xml.Linq;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    sealed partial class Projection
    {
        sealed record Anchor(int Shape,int X,int Y,int Width,int Height,int Flags);
        readonly Dictionary<int,Anchor> anchors=[];
        readonly Dictionary<int,int> shapeImages=[];
        readonly List<byte[]> drawings=[];

        void ReadDrawingAnchors()
        {
            Anchors(source.Pair(40),0,source.BodyLength);
            Anchors(source.Pair(41),source.BodyLength+StoryLength(80),StoryLength(84));
            if(anchors.Count==0)return;
            var doc=source.Pair(50);
            var group=Take(ref doc,out int kind,out _);
            if(kind!=0xf000)throw Invalid();
            while(!group.IsEmpty)
            {
                var child=Take(ref group,out kind,out _);
                if(kind!=0xf001)continue;
                while(!child.IsEmpty)
                {
                    if(drawings.Count>=256)throw new Refused("DOC_BINARY_LIMIT");
                    var entry=Take(ref child,out int atom,out _,includeHeader:true);
                    if(atom==0xf007 && entry.Length>=44)
                    {
                        var bse=entry[8..];
                        int start=36+bse[33];
                        if(start>bse.Length)throw Invalid();
                        if(start<bse.Length)drawings.Add(bse[start..].ToArray());
                        else
                        {
                            int at=I32(bse[28..]);
                            if(at==-1){drawings.Add([]);continue;}
                            var delayed=Slice(source.Word,at,source.Word.Length-at);
                            drawings.Add(Take(ref delayed,out _,out _,includeHeader:true).ToArray());
                        }
                    }
                    else drawings.Add(entry.ToArray());
                }
            }
            while(!doc.IsEmpty)
            {
                int label=doc[0];
                doc=doc[1..];
                var drawing=Take(ref doc,out kind,out _);
                if(label>1||kind!=0xf002)throw Invalid();
                Shapes(drawing,0);
            }
        }

        void Anchors(ReadOnlySpan<byte> table,int start,int length)
        {
            if(table.IsEmpty)return;
            int count=PlcCount(table,26);
            if(count>512)throw new Refused("DOC_BINARY_LIMIT");
            for(int i=0;i<count;i++)
            {
                int cp=I32(table[(4*i)..]);
                if(cp<0||cp>=length||source.Text[start+cp]!='\x08')throw Invalid();
                var spa=table[((count+1)*4+i*26)..];
                int id=I32(spa),x=I32(spa[4..]),y=I32(spa[8..]),right=I32(spa[12..]),bottom=I32(spa[16..]);
                if(!anchors.TryAdd(start+cp,new(id,x,y,checked(right-x),checked(bottom-y),U16(spa[20..]))))throw Invalid();
            }
        }

        void Shapes(ReadOnlySpan<byte> input,int depth)
        {
            if(depth>12)throw Invalid();
            while(!input.IsEmpty)
            {
                Tick();
                var container=Take(ref input,out int type,out _);
                if(type==0xf003)
                {
                    RegisterRectangleGroup(container);
                    RegisterInlineDrawingGroup(container);
                    Shapes(container,depth+1);
                }
                if(type!=0xf004)continue;
                int shape=0,image=0;
                int typeId=0,shapeFlags=0,textId=0;
                var options=new Dictionary<int,int>();
                while(!container.IsEmpty)
                {
                    var atom=Take(ref container,out int kind,out int flags);
                    if(kind==0xf00a&&atom.Length==8)
                    { shape=I32(atom); typeId=flags>>4; shapeFlags=I32(atom[4..]); }
                    if(kind==0xf00d&&atom.Length==4)textId=I32(atom);
                    if(kind is not (0xf00b or 0xf121 or 0xf122))continue;
                    int count=flags>>4;
                    if(count>128)throw new Refused("DOC_BINARY_LIMIT");
                    var props=Slice(atom,0,count*6);
                    for(int i=0;i<count;i++)
                    {
                        int op=U16(props[(i*6)..]);
                        int value=I32(props[(i*6+2)..]);
                        if(op==0x4104)image=value; // pib, a reference to the BStore.
                        options.TryAdd(op,value);
                    }
                }
                if(shape!=0&&typeId==75&&(shapeFlags&0x00c0)==0&&image!=0&&!shapeImages.TryAdd(shape,image))throw Invalid();
                if(shape!=0&&typeId is 1 or 202&&(shapeFlags&~0xa00)==0&&image==0)
                    RegisterTextBoxShape(shape,textId,options);
            }
        }

        XElement? FloatingPicture(int cp,Properties format)
        {
            if(!anchors.TryGetValue(cp,out var a)||
                a.Width is <15 or >28800||a.Height is <15 or >28800||Math.Abs((long)a.X)>31680||Math.Abs((long)a.Y)>31680)
                return null;
            if(!format.Toggle(0x0856)&&!format.Toggle(0x080a)&&
                (FloatingTextBox(a)??FloatingRectangleGroup(a)) is {} shapeDrawing)return shapeDrawing;
            bool hasPreview=shapeImages.TryGetValue(a.Shape,out int index)&&index>0&&index<=drawings.Count;
            int hor=(a.Flags>>1)&3,vert=(a.Flags>>3)&3,wr=(a.Flags>>5)&15,side=(a.Flags>>9)&15;
            if(hor>2||vert>2||side>3&&wr==2||(a.Flags&0x2000)!=0)return null;
            XElement? wrap=wr switch
            {
                3=>new XElement(WP+"wrapNone"),
                1 when hor==2&&vert==2&&a.Y==0=>new XElement(WP+"wrapTopAndBottom"),
                2 when hor==2&&vert==2&&a.Y>=0=>new XElement(WP+"wrapSquare",
                    new XAttribute("wrapText",new[]{"bothSides","left","right","largest"}[side])),
                _=>null
            };
            if(wrap is null)return null;
            var shape=new XElement(WP+"anchor",new XAttribute("simplePos",0),new XAttribute("relativeHeight",a.Shape),
                new XAttribute("behindDoc",wr==3&&(a.Flags&0x4000)!=0?1:0),
                new XAttribute("locked",(a.Flags&0x8000)!=0?1:0),new XAttribute("layoutInCell",1),new XAttribute("allowOverlap",1),
                new XElement(WP+"simplePos",new XAttribute("x",0),new XAttribute("y",0)),
                new XElement(WP+"positionH",new XAttribute("relativeFrom",new[]{"margin","page","column"}[hor]),
                    new XElement(WP+"posOffset",a.X*635L)),
                new XElement(WP+"positionV",new XAttribute("relativeFrom",new[]{"margin","page","paragraph"}[vert]),
                    new XElement(WP+"posOffset",a.Y*635L)),wrap);
            if(!hasPreview&&wr!=3)return null;
            return DrawPicture(hasPreview?FindBlip(drawings[index-1]):(null,""),a.Width,a.Height,shape);
        }

        static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> input,out int type,out int flags,bool includeHeader=false)
        {
            var header=Slice(input,0,8);
            flags=U16(header);type=U16(header[2..]);
            int length=I32(header[4..]);
            var record=Slice(input,8,length);
            if(includeHeader)record=input[..(8+length)];
            input=input[(8+length)..];
            return record;
        }
    }
}
