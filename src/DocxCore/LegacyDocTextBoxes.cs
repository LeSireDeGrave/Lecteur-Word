using System.Globalization;
using System.Xml.Linq;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    sealed partial class Projection
    {
        static readonly XNamespace Vml="urn:schemas-microsoft-com:vml",VmlWord="urn:schemas-microsoft-com:office:word";
        sealed record TextBox(int Start,int End,int TextId,int ChainLength);
        readonly Dictionary<int,TextBox> textBoxes=[];
        readonly Dictionary<int,Dictionary<int,int>> textBoxShapes=[];
        readonly HashSet<int> projectedTextBoxes=[];
        bool projectingTextBox;

        void ReadTextBoxes()
        {
            int body=source.BodyLength+StoryLength(80)+StoryLength(84)+StoryLength(92)+StoryLength(96);
            ReadTextBoxPlc(56,body,StoryLength(100));
            ReadTextBoxPlc(58,body+StoryLength(100),StoryLength(104));
        }

        void ReadTextBoxPlc(int pair,int start,int length)
        {
            var plc=source.Pair(pair);
            if(plc.IsEmpty)
            {
                if(length!=0)limitations.Add("textboxes");
                return;
            }
            int count=PlcCount(plc,22);
            if(count>256)throw new Refused("DOC_BINARY_LIMIT");
            // The final PLC entry is reserved and has no visible text.
            for(int i=0;i<count-1;i++)
            {
                int first=I32(plc[(4*i)..]),last=I32(plc[(4*(i+1))..]);
                if(first<0||first>=last||last>length)throw Invalid();
                var record=plc[((count+1)*4+i*22)..];
                if(U16(record[8..])!=0)continue;
                int chain=I32(record),shape=I32(record[14..]);
                // PlcftxbxTxt terminates each range with a separator outside the shape text.
                if(shape<=0||chain<=0||last-first<2||source.Text[start+last-1]!='\r'||
                    !textBoxes.TryAdd(shape,new(start+first,start+last-1,(i+1)<<16,chain)))throw Invalid();
            }
        }

        void RegisterTextBoxShape(int shape,int textId,Dictionary<int,int> options)
        {
            if(!textBoxes.TryGetValue(shape,out var story)||story.ChainLength!=1)return;
            if(TryTextBoxId(textId,options,out int id)&&id==story.TextId)
                textBoxShapes.TryAdd(shape,options);
        }

        static bool TryTextBoxId(int clientId,Dictionary<int,int> options,out int id)
        {
            int propertyId=options.GetValueOrDefault(0x0080);
            id=clientId!=0?clientId:propertyId;
            return clientId==0||propertyId==0||clientId==propertyId;
        }

        XElement? FloatingTextBox(Anchor a)
        {
            if(projectingTextBox||projectedTextBoxes.Contains(a.Shape)||!textBoxShapes.TryGetValue(a.Shape,out var options))
                return null;
            int horizontal=options.GetValueOrDefault(0x0390,(a.Flags>>1)&3);
            int vertical=options.GetValueOrDefault(0x0392,(a.Flags>>3)&3);
            int wrap=(a.Flags>>5)&15;
            if(horizontal>2||vertical>2||wrap!=3||(a.Flags&0x2000)!=0)return null;
            if(options.Any(pair=>pair.Key switch
                {
                    0x0004 or 0x0085 or 0x038f or 0x0391=>pair.Value!=0,
                    0x0087=>pair.Value is not (0 or 1),
                    0x00bf=>pair.Value is not (0 or 0x00040004 or 0x00040000),
                    0x023f=>pair.Value is not (0 or 0x00020000),
                    0x03bf=>pair.Value is not (0 or unchecked((int)0x80000000)),
                    0x0080 or 0x0081 or 0x0082 or 0x0083 or 0x0084 or
                    0x01bf or 0x01ff or 0x0181 or 0x01c0 or 0x01c1 or 0x01c2 or 0x01cb or
                    0x01d6 or 0x01d7 or 0xc380 or 0x0390 or 0x0392=>false,
                    _=>true
                }))return null;
            // Paint associated with a disabled stroke is inert. Solid fills use source RGB only.
            if((options.GetValueOrDefault(0x01ff)&0x00080008)!=0x00080000)return null;
            int fillFlags=options.GetValueOrDefault(0x01bf);
            int fill=options.GetValueOrDefault(0x0181,-1);
            bool filled=fillFlags==0x00100010;
            if(!filled&&fillFlags!=0x00100000||filled&&fill is <0 or >0xffffff)return null;
            int[] insets=[options.GetValueOrDefault(0x0081,91440),options.GetValueOrDefault(0x0082,45720),
                options.GetValueOrDefault(0x0083,91440),options.GetValueOrDefault(0x0084,45720)];
            if(insets.Any(value=>value is <0 or >1_828_800)||insets[0]+insets[2]>=a.Width*635L||
                insets[1]+insets[3]>=a.Height*635L)return null;
            var story=textBoxes[a.Shape];
            var content=Node("txbxContent");
            projectingTextBox=true;
            try { WriteStory(content,story.Start,story.End,false); }
            finally { projectingTextBox=false; }
            projectedTextBoxes.Add(a.Shape);
            int z=(a.Flags&0x4000)==0?a.Shape:int.MinValue+a.Shape;
            bool autoFit=options.GetValueOrDefault(0x00bf)==0x00040004;
            string style=FormattableString.Invariant(
                $"position:absolute;margin-left:{Twips(a.X)};margin-top:{Twips(a.Y)};width:{Twips(a.Width)};height:{Twips(a.Height)};z-index:{z};mso-position-horizontal:absolute;mso-position-horizontal-relative:{Basis(horizontal)};mso-position-vertical:absolute;mso-position-vertical-relative:{Basis(vertical)};v-text-anchor:{(options.GetValueOrDefault(0x0087)==1?"middle":"top")}");
            if(autoFit)style+=";mso-fit-shape-to-text:t";
            string inset=string.Join(",",insets.Select(value=>Points(value/12700d)));
            string rgb=$"#{fill&255:x2}{(fill>>8)&255:x2}{(fill>>16)&255:x2}";
            return Node("pict",new XElement(Vml+"rect",new XAttribute("style",style),new XAttribute("filled",filled?"t":"f"),
                filled?new XAttribute("fillcolor",rgb):null,
                new XAttribute("stroked","f"),new XElement(Vml+"textbox",new XAttribute("inset",inset),content),
                new XElement(VmlWord+"wrap",new XAttribute("type","none"))));

            static string Basis(int kind)=>kind switch{0=>"margin",1=>"page",_=>"text"};
            static string Twips(int value)=>Points(value/20d);
            static string Points(double value)=>value.ToString("0.######",CultureInfo.InvariantCulture)+"pt";
        }
    }
}
