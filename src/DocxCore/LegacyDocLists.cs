using System.Text;
using System.Xml.Linq;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    sealed partial class Projection
    {
        void ReadLists()
        {
            var table=source.Tail(73);
            var overrides=source.Pair(74);
            if(table.IsEmpty&&overrides.IsEmpty)return;
            if(table.Length<2||overrides.Length<4)throw Invalid();
            int count=U16(table),number=I32(overrides);
            if(count>1024||number is <0 or >2048)throw Invalid();
            var headers=Slice(table,2,count*28);
            var levels=table[(2+count*28)..];
            var numbers=Node("numbering");
            var ids=new Dictionary<int,int>();
            for(int i=0;i<count;i++)
            {
                check();
                var spec=headers[(28*i)..];
                int id=i+1;
                if(!ids.TryAdd(I32(spec),id))throw Invalid();
                int levelCount=(spec[26]&1)==1?1:9;
                var item=Node("abstractNum",Attr("abstractNumId",id));
                for(int j=0;j<levelCount;j++)
                    item.Add(ReadLevel(ref levels,j));
                numbers.Add(item);
            }
            var data=Slice(overrides,4+number*16,overrides.Length-(4+number*16));
            for(int i=0;i<number;i++)
            {
                var lfo=Slice(overrides,4+i*16,16);
                if(!ids.TryGetValue(I32(lfo),out int abstractId))throw Invalid();
                listIds.Add(i+1);
                var num=Node("num",Attr("numId",i+1),Value("abstractNumId",abstractId));
                if(data.Length<4||lfo[12]>9)throw Invalid();
                data=data[4..]; // LFOData.cp
                for(int j=0;j<lfo[12];j++)
                {
                    var level=Slice(data,0,8);
                    int start=I32(level),flags=level[4],index=flags&0xf;
                    data=data[8..];
                    if(index>8)throw Invalid();
                    var entry=Node("lvlOverride",Attr("ilvl",index));
                    if((flags&0x10)!=0)entry.Add(Value("startOverride",Math.Max(0,start)));
                    if((flags&0x20)!=0)entry.Add(ReadLevel(ref data,index));
                    num.Add(entry);
                }
                numbers.Add(num);
            }
            if(numbers.HasElements)AddWordPart("numbering.xml","numbering",numbers);
        }

        XElement ReadLevel(ref ReadOnlySpan<byte> levels,int index)
        {
            var def=Slice(levels,0,28);
            int start=I32(def),style=def[4],alignment=def[5]&3,follow=def[15];
            int chpx=def[24],papx=def[25],restart=def[26];
            bool noRestart=(def[5]&8)!=0;
            int labelOffset=28+papx+chpx;
            int length=U16(Slice(levels,labelOffset,2));
            string text=Encoding.Unicode.GetString(Slice(levels,labelOffset+2,length*2));
            var p=new Properties();var c=new Properties();
            p.Add(Slice(levels,28,papx));
            c.Add(Slice(levels,28+papx,chpx));
            levels=levels[(labelOffset+2+length*2)..];
            var label=new StringBuilder();
            foreach(char value in text)
            {
                if(value<=8)label.Append('%').Append((char)('1'+value));
                else label.Append(Clean(value.ToString()));
            }
            string? format=style switch
            {
                0=>"decimal",1=>"upperRoman",2=>"lowerRoman",3=>"upperLetter",4=>"lowerLetter",
                23=>"bullet",255=>"none",_=>null
            };
            if(format is null)limitations.Add("list-number-format");
            return Node("lvl",Attr("ilvl",index),Value("start",Math.Max(0,start)),Value("numFmt",format??"decimal"),
                noRestart?Value("lvlRestart",restart>=index?0:restart+1):null,
                Value("suff",follow==1?"space":follow==2?"nothing":"tab"),Value("lvlText",label.ToString()),
                Value("lvlJc",alignment==1?"center":alignment==2?"right":"left"),
                ParagraphProperties(p,0,null),RunProperties(-1,c));
        }

        void ApplyList(XElement paragraph,Properties p)
        {
            int list=p.Short(0x460b),level=p.Byte(0x260a);
            if(!listIds.Contains(list)||level>8)
            {limitations.Add("list-reference");return;}
            paragraph.Add(Node("numPr",Value("ilvl",level),Value("numId",list)));
        }
    }
}
