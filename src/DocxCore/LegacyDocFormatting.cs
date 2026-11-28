using System.Buffers.Binary;
using System.Text;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    sealed record FormatRun(int Start,int End,int Style,Properties Values);
    sealed record Style(int Kind,int Parent,string Name,Properties Paragraph,Properties Character);
    sealed record Section(int End,Properties Values);

    sealed class Properties
    {
        readonly Dictionary<int,byte[]> values=[];
        readonly List<(int Code,byte[] Value)> cellPaddings=[];
        internal ReadOnlySpan<byte> Get(int code)=>values.TryGetValue(code,out var bytes)?bytes:[];
        internal bool Has(int code)=>values.ContainsKey(code);
        internal void AddByte(int code,byte value)=>values[code]=[value];
        internal IEnumerable<(int Code,byte[] Value)> CellPaddings=>cellPaddings;
        internal int Byte(int code,int fallback=0)=>Get(code) is [var value,..]?value:fallback;
        internal int Short(int code,int fallback=0)=>Get(code) is {Length:>=2} span?I16(span):fallback;
        internal int UShort(int code,int fallback=0)=>Get(code) is {Length:>=2} span?U16(span):fallback;
        internal int Long(int code,int fallback=0)=>Get(code) is {Length:>=4} span?I32(span):fallback;

        internal bool Toggle(int code,bool inherited=false)=>Byte(code,128) switch
        {
            0=>false,1=>true,129=>!inherited,_=>inherited
        };

        internal void Add(ReadOnlySpan<byte> bytes)
        {
            while(bytes.Length>=2)
            {
                int code=U16(bytes), form=code>>13;
                bytes=bytes[2..];
                if(code==0 && bytes.IsEmpty) return; // PAPX can end with padding.
                int count=form switch {0 or 1=>1,2 or 4 or 5=>2,3=>4,7=>3,_=>0};
                if(form==6)
                {
                    if(bytes.IsEmpty) throw Invalid();
                    // SprmTDefTable uses a two-byte byte count that includes the second length byte.
                    if(code is 0xd606 or 0xd608)
                    {
                        if(bytes.Length<2) throw Invalid();
                        count=U16(bytes)-1;
                        bytes=bytes[2..];
                    }
                    else
                    {
                        count=bytes[0];
                        bytes=bytes[1..];
                        if(code==0xc615 && count==255)
                        {
                            int deleted=bytes.IsEmpty?0:bytes[0];
                            int additions=1+deleted*4;
                            if(additions>=bytes.Length) throw Invalid();
                            count=additions+1+bytes[additions]*3;
                        }
                    }
                }
                byte[] value=Slice(bytes,0,count).ToArray();
                values[code]=value;
                if(code is 0xd632 or 0xd634)
                {
                    if(cellPaddings.Count>=256)throw new Refused("DOC_BINARY_LIMIT");
                    cellPaddings.Add((code,value));
                }
                bytes=bytes[count..];
            }
            if(bytes is [not 0]) throw Invalid();
        }

        internal Properties Over(Properties next)
        {
            var merged=new Properties();
            foreach(var pair in values) merged.values.Add(pair.Key,pair.Value);
            foreach(var pair in next.values)
            {
                if(pair.Key is >=0x0835 and <=0x083c && pair.Value is [128 or 129])
                    merged.values[pair.Key]=[(byte)(next.Toggle(pair.Key,Toggle(pair.Key))?1:0)];
                else merged.values[pair.Key]=pair.Value;
            }
            merged.cellPaddings.AddRange(cellPaddings);
            merged.cellPaddings.AddRange(next.cellPaddings);
            if(merged.cellPaddings.Count>256)throw new Refused("DOC_BINARY_LIMIT");
            return merged;
        }

        internal Properties ForGroup(int group)
        {
            var result=new Properties();
            foreach(var pair in values)
                if(((pair.Key>>10)&7)==group)result.values.Add(pair.Key,pair.Value);
            if(group==5)result.cellPaddings.AddRange(cellPaddings);
            return result;
        }
    }

    static FormatRun[] ReadFormat(Source source,bool paragraph,Func<byte[]> data,Action check)
    {
        var plc=source.Pair(paragraph?13:12);
        if(plc.IsEmpty)return [];
        int pages=PlcCount(plc,4);
        var ranges=new List<FormatRun>();
        var word=source.Word.AsSpan(0,I32(source.Word.AsSpan(64)));
        for(int page=0;page<pages;page++)
        {
            check();
            int block=I32(plc[((pages+1)*4+page*4)..]);
            if(block<0||block>=word.Length/512)throw Invalid();
            var fkp=word.Slice(block*512,512);
            int count=fkp[511], positions=(count+1)*4, indexes=paragraph?13:1;
            if(positions+count*indexes>511)throw Invalid();
            for(int i=0;i<count;i++)
            {
                if(ranges.Count>=MaxStructure*4)throw new Refused("DOC_BINARY_LIMIT");
                int first=I32(fkp[(i*4)..]),last=I32(fkp[((i+1)*4)..]);
                if(first<0||last<first||last>word.Length)throw Invalid();
                int offset=2*fkp[positions+i*indexes],style=0;
                var properties=new Properties();
                if(offset!=0)
                {
                    if(offset<positions+count*indexes || offset>=510)throw Invalid();
                    int length=fkp[offset++];
                    if(paragraph)
                    {
                        if(length==0)length=2*fkp[offset++];
                        else length=2*length-1;
                    }
                    var record=Slice(fkp[..511],offset,length);
                    if(paragraph)
                    {
                        if(record.Length<2)throw Invalid();
                        style=U16(record);
                        record=record[2..];
                    }
                    properties.Add(record);
                    if(paragraph&&(properties.Has(0x6646)||properties.Has(0x646b)))
                    {
                        var external=data().AsSpan();
                        int at=properties.Long(0x6646,properties.Long(0x646b));
                        properties.Add(Slice(external,checked(at+2),U16(Slice(external,at,2))));
                    }
                }
                ranges.Add(new(first,last,style,properties));
            }
        }
        ranges.Sort((a,b)=>a.Start.CompareTo(b.Start));
        for(int i=1;i<ranges.Count;i++)if(ranges[i-1].End>ranges[i].Start)throw Invalid();
        return ranges.ToArray();
    }

    static FormatRun? FindFormat(FormatRun[] runs,int position)
    {
        int lo=0,hi=runs.Length-1;
        while(lo<=hi)
        {
            int mid=(lo+hi)/2;
            var r=runs[mid];
            if(position<r.Start)hi=mid-1;
            else if(position>=r.End)lo=mid+1;
            else return r;
        }
        return null;
    }

    static Style?[] ReadStyles(Source source,Action check)
    {
        var table=source.Pair(1);
        if(table.IsEmpty)return [];
        int header=U16(Slice(table,0,2));
        var info=Slice(table,2,header);
        if(info.Length<4)throw Invalid();
        int count=U16(info),fixedLength=U16(info[2..]);
        if(count>4094||fixedLength<10)throw Invalid();
        var result=new Style?[count];
        var input=table[(2+header)..];
        for(int i=0;i<count;i++)
        {
            if(i%128==0)check();
            int length=U16(Slice(input,0,2));
            var style=Slice(input,2,length);
            input=input[(2+length)..];
            if(style.IsEmpty)continue;
            if(style.Length<fixedLength+4)throw Invalid();
            int flags=U16(style[2..]),kind=flags&15,parent=flags>>4,upx=U16(style[4..])&15;
            if(kind is not (1 or 2))continue;
            int characters=U16(style[fixedLength..]);
            string name=Encoding.Unicode.GetString(Slice(style,fixedLength+2,characters*2));
            var records=Slice(style,fixedLength+4+characters*2,style.Length-(fixedLength+4+characters*2));
            var p=new Properties();var c=new Properties();
            for(int j=0;j<upx;j++)
            {
                int size=U16(Slice(records,0,2));
                var record=Slice(records,2,size);
                records=Slice(records,2+size+(size&1),records.Length-(2+size+(size&1)));
                if(j==0&&kind==1&&record.Length>=2)p.Add(record[2..]);
                if(j==(kind==1?1:0))c.Add(record);
            }
            result[i]=new(kind,parent,name,p,c);
        }
        return result;
    }

    static string[] ReadFonts(Source source)
    {
        var table=source.Pair(15);
        if(table.IsEmpty)return [];
        int count=U16(Slice(table,0,2)),extra=U16(Slice(table,2,2));
        if(count>1024 || extra!=0)throw Invalid();
        var result=new string[count];
        int position=4;
        for(int i=0;i<count;i++)
        {
            int bytes=Slice(table,position,1)[0]+1;
            var entry=Slice(table,position,bytes);
            if(entry.Length<42)throw Invalid();
            var name=Encoding.Unicode.GetString(entry[40..]);
            result[i]=name.Split('\0',2)[0];
            position+=bytes;
        }
        return result;
    }

    static Section[] ReadSections(Source source)
    {
        var table=source.Pair(6);
        if(table.IsEmpty)return [new(source.BodyLength,new())];
        int count=PlcCount(table,12);
        if(count is 0 or >256 || I32(table)!=0)throw Invalid();
        var sections=new List<Section>();
        int start=0;
        for(int i=0;i<count;i++)
        {
            int end=Math.Min(source.BodyLength,I32(table[((i+1)*4)..]));
            if(end<start || (i<count-1 && (end==start || source.Text[end-1]!='\f')))throw Invalid();
            int at=I32(table[((count+1)*4+12*i+2)..]);
            var values=new Properties();
            if(at!=-1)
                values.Add(Slice(source.Word,checked(at+2),U16(Slice(source.Word,at,2))));
            sections.Add(new(end,values));
            start=end;
        }
        if(start!=source.BodyLength)throw Invalid();
        return sections.ToArray();
    }

    static int PlcCount(ReadOnlySpan<byte> bytes,int entrySize)
    {
        if(bytes.Length<4||(bytes.Length-4)%(4+entrySize)!=0)throw Invalid();
        return (bytes.Length-4)/(4+entrySize);
    }

    static short I16(ReadOnlySpan<byte> bytes)=>BinaryPrimitives.ReadInt16LittleEndian(bytes);
}
