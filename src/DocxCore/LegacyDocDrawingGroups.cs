using System.Globalization;
using System.Xml.Linq;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    sealed partial class Projection
    {
        sealed record GroupShape(int Id,int Kind,int Flags,DrawingBox Box,int TextId,Dictionary<int,int> Options);
        readonly Dictionary<int,(DrawingBox Grid,GroupShape[] Shapes)> inlineDrawingGroups=[];

        void RegisterInlineDrawingGroup(ReadOnlySpan<byte> input)
        {
            if(input.IsEmpty)return;
            var parent=Take(ref input,out int kind,out _);
            if(kind!=0xf004||ReadGroupShape(parent,root:true) is not {} root)return;
            var children=new List<GroupShape>();
            while(!input.IsEmpty)
            {
                Tick();
                var child=Take(ref input,out kind,out _);
                if(kind!=0xf004||children.Count>=64||ReadGroupShape(child,root:false) is not {} shape||
                    !root.Box.Contains(shape.Box))return;
                // The OfficeArt canvas boundary carries no paint or BLIP.
                if(shape.Kind==75)
                {
                    if(children.Count!=0||shape.Box!=root.Box||shape.TextId!=0||
                        !shape.Options.OrderBy(p=>p.Key).SequenceEqual(new Dictionary<int,int>
                        {
                            [0x007f]=0x40004,[0x0158]=0,[0x017f]=0x390039,
                            [0x01bf]=0x110001,[0x01ff]=0x80000,[0x033f]=0x100000
                        }))return;
                    continue;
                }
                children.Add(shape);
            }
            if(children.Count>0)inlineDrawingGroups.TryAdd(root.Id,(root.Box,children.ToArray()));
        }

        static GroupShape? ReadGroupShape(ReadOnlySpan<byte> input,bool root)
        {
            int id=0,kind=0,flags=0,text=0;
            bool hasTextBox=false;
            DrawingBox? box=null;
            var options=new Dictionary<int,int>();
            while(!input.IsEmpty)
            {
                var atom=Take(ref input,out int type,out int version);
                if(type==0xf00a)
                {
                    if(id!=0||atom.Length!=8)return null;
                    kind=version>>4;id=I32(atom);flags=I32(atom[4..]);
                    if(root? kind!=0||(flags&~0xa00)!=1:
                        kind is not (1 or 3 or 20 or 75)||(flags&~0xac0)!=2)return null;
                }
                else if(type==(root?0xf009:0xf00f))
                {
                    if(atom.Length!=16||box is not null)return null;
                    int x=I32(atom),y=I32(atom[4..]),right=I32(atom[8..]),bottom=I32(atom[12..]);
                    if(Math.Abs((long)x)>1_000_000||Math.Abs((long)y)>1_000_000||
                        Math.Abs((long)right)>1_000_000||Math.Abs((long)bottom)>1_000_000||right<x||bottom<y)return null;
                    box=new(x,y,right-x,bottom-y);
                }
                else if(type==0xf00d&&!root&&atom.Length==4&&!hasTextBox)
                {
                    text=I32(atom);
                    hasTextBox=true;
                }
                else if(type is 0xf00b or 0xf121 or 0xf122)
                {
                    int count=version>>4;
                    if(count>32||atom.Length<count*6)return null;
                    for(int i=0;i<count;i++)
                    {
                        int property=U16(atom[(i*6)..]),value=I32(atom[(i*6+2)..]);
                        if(!options.TryAdd(property,value)&&property!=0x03bf)return null;
                    }
                }
                else if(type is not (0xf010 or 0xf011))return null;
            }
            if(id<=0||box is null||kind!=20&&(box.Width==0||box.Height==0))return null;
            if(root&&options.Any(p=>p.Key is not (0x007f or 0x0388 or 0x038f or 0x0390 or 0x0391 or 0x0392 or
                0x03bf or 0x0500 or 0x0501 or 0xc504 or 0x0505 or 0x0506 or 0x0507 or 0xc508 or 0x053f)))return null;
            if(!root&&!TryTextBoxId(text,options,out text))return null;
            return new(id,kind,flags,box,text,options);
        }

        bool TryInlineDrawingGroup(int start,int limit,out XElement picture,out int end)
        {
            picture=null!;
            end=-1;
            if(projectingTextBox)return false;
            var input=source.Text.AsSpan(start+1,Math.Min(limit-start-1,128));
            int separator=input.IndexOf('\x14');
            if(separator<0||!GroupInstruction(input[..separator])||
                !input[(separator+1)..].StartsWith("\x08\x01\x15".AsSpan(),StringComparison.Ordinal))return false;
            int anchorCp=start+separator+2;
            if(!anchors.TryGetValue(anchorCp,out var anchor)||!inlineDrawingGroups.TryGetValue(anchor.Shape,out var group)||
                ((anchor.Flags>>5)&15)!=3||(anchor.Flags&0x6000)!=0||anchor.X!=0||anchor.Y!=0)return false;
            var position=Position(anchorCp+1);
            var properties=(FindFormat(characters,position.File)?.Values??empty).Over(PieceProperties(position.Piece.Modification,2));
            if(!properties.Has(0x6a03))return false;
            var stream=data??=source.Streams("Data");
            int offset=properties.Long(0x6a03);
            if(offset<0||offset>stream.Length-68)return false;
            var head=stream.AsSpan(offset,68);
            int length=I32(head);
            if(length<68||length>stream.Length-offset||U16(head[4..])!=68||U16(head[6..])!=0x64)return false;
            // Preserve any independent passive representation; collapse only the empty paired PICF.
            if(!EmptyGroupPicture(stream.AsSpan(offset+68,length-68)))return false;
            int width=I16(head[28..])*U16(head[32..])/1000,height=I16(head[30..])*U16(head[34..])/1000;
            if(width is <15 or >28800||height is <15 or >28800)return false;
            var xml=new XElement(Vml+"group",new XAttribute("style",$"position:absolute;width:{Points(width/20d)};height:{Points(height/20d)}"),
                new XAttribute("coordsize",FormattableString.Invariant($"{group.Grid.Width},{group.Grid.Height}")),
                new XAttribute("coordorigin",FormattableString.Invariant($"{group.Grid.Left},{group.Grid.Top}")));
            var stories=new List<(XElement Content,int Shape,TextBox Story)>();
            foreach(var shape in group.Shapes)
            {
                if(InlineGroupMember(shape,stories) is not {} element)return false;
                xml.Add(element);
            }
            projectingTextBox=true;
            try
            {
                foreach(var (content,id,story) in stories)
                {
                    WriteStory(content,story.Start,story.End,false);
                    projectedTextBoxes.Add(id);
                }
            }
            finally{projectingTextBox=false;}
            picture=Node("pict",xml);
            end=anchorCp+2;
            return true;
        }

        static bool EmptyGroupPicture(ReadOnlySpan<byte> data)
        {
            if(data.Length!=76)return false;
            var shape=Take(ref data,out int type,out int version);
            if(type!=0xf004||version!=15||!data.IsEmpty)return false;
            var header=Take(ref shape,out type,out version);
            if(type!=0xf00a||version!=0x04b2||header.Length!=8||I32(header[4..])!=0xa00)return false;
            var options=Take(ref shape,out type,out version);
            // A shape reference with no pib, followed by the anchor only.
            if(type!=0xf00b||version!=0x33||!options.SequenceEqual(new byte[]
                {0x7f,0,0x40,1,0x40,1,0,1,0x10,0,0xff,0xff,1,1,0xf0,0xff,0,0}))return false;
            var tertiary=Take(ref shape,out type,out version);
            if(type!=0xf122||version!=0x13||!tertiary.SequenceEqual(new byte[]{0x3f,5,1,0,1,0}))return false;
            var anchor=Take(ref shape,out type,out version);
            return type==0xf010&&version==0&&anchor.Length==4&&
                I32(anchor) is unchecked((int)0x80000000) or unchecked((int)0x80000001)&&shape.IsEmpty;
        }

        static bool GroupInstruction(ReadOnlySpan<char> instruction)
        {
            instruction=instruction.Trim();
            if(!instruction.StartsWith("SHAPE",StringComparison.OrdinalIgnoreCase)||instruction.Length<6||
                !char.IsWhiteSpace(instruction[5]))return false;
            instruction=instruction[5..].TrimStart();
            if(!instruction.StartsWith("\\*")||instruction.Length<3||!char.IsWhiteSpace(instruction[2]))return false;
            return instruction[2..].TrimStart().Equals("MERGEFORMAT",StringComparison.OrdinalIgnoreCase);
        }

        XElement? InlineGroupMember(GroupShape shape,List<(XElement,int,TextBox)> stories)
        {
            var options=shape.Options;
            if(options.Any(p=>p.Key switch
                {
                    0x0080 or 0x0081 or 0x0082 or 0x0083 or 0x0084 or 0x008a or 0x0181 or 0x01c0 or 0x01cb or 0xc380=>false,
                    0x0085=>p.Value is not (0 or 2),0x0087=>p.Value is not (0 or 1),
                    0x00bf=>p.Value is not (0 or 0x190010 or 0x1b0012),
                    0x030a=>p.Value is not (0 or 0xffff),
                    0x01bf=>p.Value is not (0x100000 or 0x100010),
                    0x01ff=>p.Value is not (0x80000 or 0x80008),
                    _=>true
                }))return null;
            bool fill=options.GetValueOrDefault(0x01bf)==0x100010;
            bool line=options.GetValueOrDefault(0x01ff)==0x80008;
            int fillColor=options.GetValueOrDefault(0x0181,-1),lineColor=options.GetValueOrDefault(0x01c0);
            int weight=options.GetValueOrDefault(0x01cb,9525);
            if(fill&&fillColor is <0 or >0xffffff||line&&(lineColor is <0 or >0xffffff||weight is <0 or >127000)||
                shape.Kind==20&&(!line||fill||shape.TextId!=0)||shape.Kind!=20&&(shape.Flags&0xc0)!=0)
                return null;
            var box=shape.Box;
            string style=FormattableString.Invariant($"position:absolute;left:{box.Left};top:{box.Top};width:{box.Width};height:{box.Height}");
            var node=new XElement(Vml+(shape.Kind==20?"line":shape.Kind==3?"oval":"rect"),
                new XAttribute("style",style+";v-text-anchor:"+(options.GetValueOrDefault(0x0087)==1?"middle":"top")),
                new XAttribute("filled",fill?"t":"f"),fill?new XAttribute("fillcolor",Rgb(fillColor)):null,
                new XAttribute("stroked",line?"t":"f"),line?new XAttribute("strokecolor",Rgb(lineColor)):null,
                line?new XAttribute("strokeweight",weight==0?".25pt":Points(weight/12700d)):null);
            if(shape.Kind==20)
                node.SetAttributeValue("flip",(shape.Flags&0xc0) switch{0x40=>"x",0x80=>"y",0xc0=>"xy",_=>""});
            if(shape.TextId==0)return textBoxes.ContainsKey(shape.Id)?null:node;
            if(!textBoxes.TryGetValue(shape.Id,out var story)||story.ChainLength!=1||story.TextId!=shape.TextId||
                projectedTextBoxes.Contains(shape.Id)||
                stories.Any(s=>s.Item2==shape.Id))return null;
            int[] insets=[options.GetValueOrDefault(0x0081,91440),options.GetValueOrDefault(0x0082,45720),
                options.GetValueOrDefault(0x0083,91440),options.GetValueOrDefault(0x0084,45720)];
            if(insets.Any(i=>i is <0 or >1_828_800))return null;
            var content=Node("txbxContent");
            node.Add(new XElement(Vml+"textbox",new XAttribute("inset",string.Join(",",insets.Select(i=>Points(i/12700d)))),
                new XAttribute("style","mso-wrap-style:"+(options.GetValueOrDefault(0x0085)==2?"none":"square")),content));
            stories.Add((content,shape.Id,story));
            return node;

            static string Rgb(int bgr)=>$"#{bgr&255:x2}{(bgr>>8)&255:x2}{(bgr>>16)&255:x2}";
        }

        static string Points(double value)=>value.ToString("0.######",CultureInfo.InvariantCulture)+"pt";
    }
}
