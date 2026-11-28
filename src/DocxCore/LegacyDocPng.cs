using System.Buffers.Binary;
using System.IO.Compression;

namespace LecteurWord.DocxCore;

internal static partial class LegacyDoc
{
    // Normalize only the admitted Adam7 subset in a DOC projection. The shared document decoder's gate still applies.
    static class InterlacedPng
    {
        const int MaxBytes=8*1024*1024,MaxPixels=4_000_000;
        static readonly (int X,int Y,int Dx,int Dy)[] Passes=[(0,0,8,8),(4,0,8,8),(0,4,4,8),
            (2,0,4,4),(0,2,2,4),(1,0,2,2),(0,1,1,2)];
        static readonly uint[] CrcTable=Enumerable.Range(0,256).Select(i=>
        {
            uint crc=(uint)i;
            for(int j=0;j<8;j++)crc=(crc&1)==0?crc>>1:0xedb88320u^(crc>>1);
            return crc;
        }).ToArray();

        internal static byte[]? Normalize(ReadOnlySpan<byte> input,Action check)
        {
            if(input.Length<33||input.Length>MaxBytes)return null;
            if(input[28]==0)return input.ToArray();
            if(input[28]!=1)return null;
            using var compressed=new MemoryStream();
            byte[]? header=null,srgb=null;
            bool ended=false,hasData=false,dataEnded=false,gamma=false;
            var chunks=input[8..];
            for(int i=0;chunks.Length>=12;i++)
            {
                if(i>4096)return null;
                check();
                int length=BinaryPrimitives.ReadInt32BigEndian(chunks);
                if(length<0||length>chunks.Length-12)return null;
                var type=chunks.Slice(4,4);
                var payload=chunks.Slice(8,length);
                if(Crc(chunks.Slice(4,length+4))!=BinaryPrimitives.ReadUInt32BigEndian(chunks[(8+length)..]))return null;
                chunks=chunks[(12+length)..];
                if(i==0)
                {
                    if(!type.SequenceEqual("IHDR"u8)||length!=13||payload[8]!=8||payload[9] is not (2 or 6)||
                        payload[10]!=0||payload[11]!=0||payload[12]!=1)return null;
                    header=payload.ToArray();
                }
                else if(type.SequenceEqual("IDAT"u8))
                {
                    if(dataEnded)return null;
                    compressed.Write(payload);
                    hasData=true;
                }
                else if(type.SequenceEqual("IEND"u8))
                {
                    ended=hasData&&length==0&&chunks.IsEmpty;
                    break;
                }
                else
                {
                    if(hasData)dataEnded=true;
                    if(type.SequenceEqual("iCCP"u8)||type.SequenceEqual("cICP"u8)||type.SequenceEqual("tRNS"u8))return null;
                    if(type.SequenceEqual("sRGB"u8))
                    {
                        if(hasData||srgb is not null||length!=1||payload[0]>3)return null;
                        srgb=payload.ToArray();
                    }
                    else if(type.SequenceEqual("gAMA"u8)||type.SequenceEqual("cHRM"u8))gamma=true;
                    else if(!type.SequenceEqual("PLTE"u8)&&(type[0]&0x20)==0)return null;
                }
            }
            if(!ended||header is null||gamma&&srgb is null)return null;
            int width=BinaryPrimitives.ReadInt32BigEndian(header),height=BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
            if(width is <1 or >8192||height is <1 or >8192||(long)width*height>MaxPixels)return null;
            int channels=header[9]==6?4:3;
            var pixels=new byte[width*height*channels];
            try
            {
                compressed.Position=0;
                using(var reader=new ZLibStream(compressed,CompressionMode.Decompress,true))
                {
                    foreach(var (x,y,dx,dy) in Passes)
                    {
                        if(x>=width||y>=height)continue;
                        int count=(width-x+dx-1)/dx;
                        var previous=new byte[count*channels];var row=new byte[previous.Length];
                        for(int py=y;py<height;py+=dy)
                        {
                            if((py&31)==0)check();
                            int filter=reader.ReadByte();
                            if(filter is <0 or >4)return null;
                            reader.ReadExactly(row);
                            for(int i=0;i<row.Length;i++)
                            {
                                int left=i<channels?0:row[i-channels],above=previous[i],diagonal=i<channels?0:previous[i-channels];
                                int predictor=filter switch {1=>left,2=>above,3=>(left+above)/2,4=>Paeth(left,above,diagonal),_=>0};
                                row[i]=unchecked((byte)(row[i]+predictor));
                            }
                            for(int i=0;i<count;i++)
                                row.AsSpan(i*channels,channels).CopyTo(pixels.AsSpan((py*width+x+i*dx)*channels,channels));
                            (previous,row)=(row,previous);
                        }
                    }
                    if(reader.ReadByte()!=-1)return null;
                }
                using var deflated=new MemoryStream();
                using(var writer=new ZLibStream(deflated,CompressionLevel.Fastest,true))
                    for(int y=0;y<height;y++)
                    {
                        if((y&31)==0)check();
                        writer.WriteByte(0);
                        writer.Write(pixels.AsSpan(y*width*channels,width*channels));
                    }
                if(deflated.Length>MaxBytes-100)return null;
                using var result=new MemoryStream();
                result.Write(input[..8]);
                header[12]=0;
                Chunk(result,"IHDR"u8,header);
                if(srgb is not null)Chunk(result,"sRGB"u8,srgb);
                Chunk(result,"IDAT"u8,deflated.GetBuffer().AsSpan(0,(int)deflated.Length));
                Chunk(result,"IEND"u8,[]);
                return result.ToArray();
            }
            catch(Exception error) when(error is InvalidDataException or IOException){return null;}
        }

        static int Paeth(int a,int b,int c)
        {
            int p=a+b-c,x=Math.Abs(p-a),y=Math.Abs(p-b),z=Math.Abs(p-c);
            return x<=y&&x<=z?a:y<=z?b:c;
        }

        static uint Crc(ReadOnlySpan<byte> a,ReadOnlySpan<byte> b=default)
        {
            uint crc=uint.MaxValue;
            foreach(byte v in a)crc=CrcTable[(crc^v)&255]^(crc>>8);
            foreach(byte v in b)crc=CrcTable[(crc^v)&255]^(crc>>8);
            return ~crc;
        }

        static void Chunk(Stream output,ReadOnlySpan<byte> type,ReadOnlySpan<byte> data)
        {
            Span<byte> number=stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number,data.Length);
            output.Write(number);
            output.Write(type);
            output.Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(number,Crc(type,data));
            output.Write(number);
        }
    }
}
