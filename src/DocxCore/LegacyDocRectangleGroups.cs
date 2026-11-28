using System.Globalization;
using System.Xml.Linq;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    sealed partial class Projection
    {
        sealed record DrawingBox(int Left,int Top,int Width,int Height)
        {
            internal bool Contains(DrawingBox child)=>child.Left>=Left&&child.Top>=Top&&
                child.Left+child.Width<=Left+Width&&child.Top+child.Height<=Top+Height;
        }
        sealed record RectangleGroup(DrawingBox Grid,(DrawingBox Box,int Color)[] Members,Dictionary<int,int> Options);
        readonly Dictionary<int,RectangleGroup> rectangleGroups=[];

        void RegisterRectangleGroup(ReadOnlySpan<byte> records)
        {
            if(records.IsEmpty)return;
            var group=Take(ref records,out int parent,out _);
            if(parent!=0xf004||!ReadRectangle(group,true,out int id,out var grid,out _,out var options))return;
            var children=new List<(DrawingBox,int)>();
            while(!records.IsEmpty)
            {
                Tick();
                var member=Take(ref records,out int type,out _);
                if(type!=0xf004||children.Count>=64||
                    !ReadRectangle(member,false,out _,out var box,out int rgb,out _)||!grid.Contains(box))return;
                children.Add((box,rgb));
            }
            if(children.Count!=0&&!rectangleGroups.TryAdd(id,new(grid,children.ToArray(),options)))throw Invalid();
        }

        static bool ReadRectangle(ReadOnlySpan<byte> records,bool group,out int id,out DrawingBox box,
            out int color,out Dictionary<int,int> options)
        {
            id=0;color=0;box=null!;
            options=[];
            while(!records.IsEmpty)
            {
                var atom=Take(ref records,out int type,out int version);
                if(type==0xf00a)
                {
                    if(atom.Length!=8||id!=0)return false;
                    int flags=I32(atom[4..]);
                    if(group?(flags&~0xa00)!=1:(version>>4)!=1||(flags&~0xa00)!=2)return false;
                    id=I32(atom);
                }
                else if(type==(group?0xf009:0xf00f))
                {
                    if(atom.Length!=16||box is not null)return false;
                    int left=I32(atom),top=I32(atom[4..]),right=I32(atom[8..]),bottom=I32(atom[12..]);
                    if(Math.Abs((long)left)>1_000_000||Math.Abs((long)top)>1_000_000||
                        Math.Abs((long)right)>1_000_000||Math.Abs((long)bottom)>1_000_000||right<=left||bottom<=top)return false;
                    box=new(left,top,right-left,bottom-top);
                }
                else if(type is 0xf00b or 0xf121 or 0xf122)
                {
                    int count=version>>4;
                    if(count>32||atom.Length<count*6)return false;
                    for(int i=0;i<count;i++)
                        if(!options.TryAdd(U16(atom[(i*6)..]),I32(atom[(i*6+2)..])))return false;
                }
                else if(type is not (0xf010 or 0xf011))return false;
            }
            if(id<=0||box is null)return false;
            if(group)return options.All(pair=>pair.Key switch
            {
                0x0384 or 0x0386 or 0x038f or 0x0391=>pair.Value==0,
                0x0390 or 0x0392=>pair.Value is >=0 and <=2,
                0x007f=>pair.Value is 0 or 0x00040004,
                0x03bf=>pair.Value is 0 or unchecked((int)0x80000000),
                0xc380=>true,
                _=>false
            });
            color=options.GetValueOrDefault(0x0181,-1);
            return color is >=0 and <=0xffffff&&(options.GetValueOrDefault(0x01ff)&0x00080008)==0x00080000&&
                options.All(pair=>pair.Key switch
                {
                    0x0085 or 0x0087 or 0x0183 or 0x01c0 or 0x01c1 or 0x01c2 or 0x01cb or
                    0x01d6 or 0x01d7 or 0x01ff or 0xc380=>true,
                    0x0180=>pair.Value==0,
                    0x0181=>true,
                    0x01bf=>pair.Value==0x00100010,
                    0x0182=>pair.Value==0x10000,
                    0x023f=>pair.Value is 0 or 0x00020000,
                    0x03bf=>pair.Value is 0 or 0x00200020,
                    _=>false
                });
        }

        XElement? FloatingRectangleGroup(Anchor anchor)
        {
            if(!rectangleGroups.TryGetValue(anchor.Shape,out var group)||((anchor.Flags>>5)&15)!=3||
                (anchor.Flags&0x2000)!=0)return null;
            var grid=group.Grid;
            int h=group.Options.GetValueOrDefault(0x0390,(anchor.Flags>>1)&3);
            int v=group.Options.GetValueOrDefault(0x0392,(anchor.Flags>>3)&3);
            if(h is <0 or >2||v is <0 or >2)return null;
            int z=(anchor.Flags&0x4000)==0?anchor.Shape:int.MinValue+anchor.Shape;
            string style=FormattableString.Invariant(
                $"position:absolute;margin-left:{Points(anchor.X)};margin-top:{Points(anchor.Y)};width:{Points(anchor.Width)};height:{Points(anchor.Height)};z-index:{z};mso-position-horizontal-relative:{Basis(h)};mso-position-vertical-relative:{Basis(v)}");
            return Node("pict",new XElement(Vml+"group",new XAttribute("style",style),
                new XAttribute("coordsize",FormattableString.Invariant($"{grid.Width},{grid.Height}")),
                group.Members.Select(member=>Shape(member.Box,member.Color))));

            XElement Shape(DrawingBox box,int color)=>new(Vml+"shape",
                new XAttribute("style",FormattableString.Invariant(
                    $"position:absolute;left:{box.Left-grid.Left};top:{box.Top-grid.Top};width:{box.Width};height:{box.Height}")),
                new XAttribute("filled","t"),new XAttribute("stroked","f"),
                new XAttribute("fillcolor",$"#{color&255:x2}{(color>>8)&255:x2}{(color>>16)&255:x2}"),
                new XAttribute("coordsize","21600,21600"),new XAttribute("path","m0,0l21600,0,21600,21600,0,21600xe"));

            static string Basis(int kind)=>kind switch{0=>"margin",1=>"page",_=>"text"};
            static string Points(int twips)=>(twips/20d).ToString("0.00",CultureInfo.InvariantCulture)+"pt";
        }
    }
}
