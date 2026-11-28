using System.Collections.Immutable;
using System.Text;
using SkiaSharp;

namespace LecteurWord.Flow;

internal static partial class MetafileReader
{
    sealed record WmfLogicalFont(string Family,short Height,short Width,short Escapement,short Orientation,
        short Weight,byte Italic,byte Underline,byte Strike,byte Charset);

    sealed class WmfTextPlayback(CancellationToken token):IDisposable
    {
        readonly FontResolver.FaceSelection faces=new(new(),token.ThrowIfCancellationRequested);
        readonly ImmutableArray<MetafileText>.Builder outlines=ImmutableArray.CreateBuilder<MetafileText>();
        int characters,outlineBytes;
        internal WmfLogicalFont? Font {get;set;}
        internal uint Color {get;set;}
        internal uint BackgroundColor {get;set;}=0xffffff;
        internal ushort Alignment {get;set;}
        internal bool Transparent {get;set;}
        internal ImmutableArray<MetafileText> Outlines=>outlines.ToImmutable();
        internal bool HasDrawn=>outlines.Count!=0;

        // MS-WMF §2.2.1.2. The font object is validated again when selected for actual output.
        internal static WmfLogicalFont ReadFont(ReadOnlySpan<byte> data)
        {
            var name=data[18..50];
            int end=name.IndexOf((byte)0);
            if(end<=0||!Printable(name[..end]))throw Invalid("Nom de fonte WMF absent ou non qualifié.");
            return new(Encoding.ASCII.GetString(name[..end]),I16(data,0),I16(data,2),I16(data,4),I16(data,6),
                I16(data,8),data[10],data[11],data[12],data[13]);
        }

        internal void Place(ReadOnlySpan<byte> record,Builder picture,bool binaryDoc=false)
        {
            if(record.Length<8||!WmfRgb(Color,out uint rgb)||
                Font is not {Height:>=-4096 and <=4096 and not 0,Width:>=0 and <=4096,Escapement:0,Orientation:0,Weight:>=0 and <=1000,
                    Italic:0 or 1,Underline:0,Strike:0,Charset:0 or 1 or 2} logical||
                (!binaryDoc&&(!Transparent||Alignment is not (24 or 25)||logical.Height>=0||logical.Width!=0||
                    logical.Weight is not (400 or 700))))
                throw Invalid("État ou options EXTTEXTOUT WMF hors profil.");
            int options=U16(record,6),horizontal=Alignment&6,vertical=Alignment&24;
            if(binaryDoc?(options&~6)!=0||horizontal==4||vertical==16||(Alignment&~31)!=0:options!=0)
                throw Invalid("Alignement ou découpage EXTTEXTOUT WMF hors profil.");
            int textStart=options==0?8:16;
            int length=U16(record,4);
            int advanceStart=textStart+((length+1)&~1);
            bool explicitAdvances=record.Length==advanceStart+length*2;
            if(length==0||length>4096-characters||!explicitAdvances&&(!binaryDoc||record.Length!=advanceStart))
                throw Invalid("Longueur du texte ou nombre d’avances EXTTEXTOUT WMF hors profil.");
            var bytes=record.Slice(textStart,length);
            bool symbol=logical.Charset==2||logical.Charset==1&&logical.Family.Equals("Symbol",StringComparison.OrdinalIgnoreCase);
            if(!symbol&&!binaryDoc&&!Printable(bytes))throw Invalid("Encodage de caractères EXTTEXTOUT WMF hors profil.");
            bool update=(Alignment&1)!=0;
            var origin=update?picture.Current??throw Invalid("Position courante WMF absente."):
                new MetafilePoint(I16(record,2),I16(record,0));
            bool bold=logical.Weight>=600,italic=logical.Italic!=0;
            var resolution=faces.ExactInstalled(logical.Family,bold,italic);
            bool namedSymbol=false,simulated=false;
            if(resolution is null&&symbol&&logical.Family.Equals("Symbol",StringComparison.OrdinalIgnoreCase)&&!bold)
            {
                resolution=faces.ExactInstalled("Standard Symbols PS",false,italic);
                if(resolution is null&&italic)
                {
                    resolution=faces.ExactInstalled("Standard Symbols PS",false,false);
                    simulated=resolution is not null;
                }
                namedSymbol=resolution is not null;
            }
            if(resolution is null&&!symbol&&Compatible(logical.Family) is {} compatible)
                resolution=faces.ExactInstalled(compatible,bold,italic);
            if(resolution is null&&logical.Family.Equals("DejaVu Serif",StringComparison.OrdinalIgnoreCase))
                resolution=faces.Bundled(bold,italic);
            if(resolution is null)throw Invalid("Face exacte du texte WMF indisponible : "+logical.Family+".");
            using var face=FontResolver.Open(resolution);
            if(face.GetTableSize(0x66766172)>0)throw Invalid("Variation de fonte WMF hors profil.");
            var cmap=symbol&&!namedSymbol&&face.GetTableSize(0x636d6170) is >0 and <=1_048_576?
                face.GetTableData(0x636d6170)??[]:[];
            using var font=new SKFont(face,Math.Abs((int)logical.Height)){Hinting=SKFontHinting.None,LinearMetrics=true,Subpixel=true};
            if(logical.Height>0)
            {
                var initial=font.Metrics;
                float cellHeight=initial.Descent-initial.Ascent;
                if(cellHeight<=0)throw Invalid("Métriques de fonte WMF hors profil.");
                font.Size*=logical.Height/cellHeight;
            }
            if(logical.Width!=0)
            {
                float average=font.Metrics.AverageCharacterWidth;
                if(average<=0||logical.Width/average is <.125f or >8)
                    throw Invalid("Largeur moyenne de fonte WMF hors profil.");
                font.ScaleX=logical.Width/average;
            }
            var names=namedSymbol?ReadSymbolNames(resolution,bytes):null;
            using var drawn=new SKPath();
            var glyphs=new ushort[length];
            for(int i=0;i<bytes.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                ushort glyph;
                if(names is not null)glyph=names[i];
                else if(symbol)
                {
                    var mapping=SymbolCmap.Lookup(cmap,bytes[i],face.GlyphCount,token.ThrowIfCancellationRequested);
                    if(mapping.Status!=SymbolCmap.Status.Present)throw Invalid("Table symbolique de la fonte WMF indisponible.");
                    glyph=mapping.Glyph;
                }
                else glyph=font.GetGlyph(WmfCharacter(bytes[i]));
                if(glyph==0)throw Invalid($"Glyphe WMF manquant dans {logical.Family} pour l’octet 0x{bytes[i]:X2}.");
                glyphs[i]=glyph;
            }
            var advances=explicitAdvances?new float[length]:font.GetGlyphWidths(glyphs,null);
            if(explicitAdvances)
                for(int i=0;i<length;i++)advances[i]=I16(record,advanceStart+i*2);
            float width=advances.Sum();
            float x=origin.X-(horizontal==6?width/2:horizontal==2?width:0);
            float baseline=origin.Y-(vertical==0?font.Metrics.Ascent:vertical==8?font.Metrics.Descent:0);
            float start=x;
            int left=binaryDoc?picture.Left:0,top=binaryDoc?picture.Top:0;
            PageRect? rect=null;
            if(options!=0)
            {
                int x0=I16(record,8),y0=I16(record,10),x1=I16(record,12),y1=I16(record,14);
                if(x1<=x0||y1<=y0)throw Invalid("Rectangle EXTTEXTOUT WMF invalide.");
                rect=new(x0-left,y0-top,x1-x0,y1-y0);
            }
            for(int i=0;i<glyphs.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                ushort glyph=glyphs[i];
                using var contour=font.GetGlyphPath(glyph);
                if(contour is {IsEmpty:false})
                {
                    // GDI-compatible default shear as exercised by Wine's FreeType backend.
                    if(simulated)contour.Transform(new SKMatrix{ScaleX=1,ScaleY=1,SkewX=-.25f,Persp2=1});
                    var bounds=contour.TightBounds;
                    picture.CheckTextInk(x+bounds.Left,baseline+bounds.Top,x+bounds.Right,baseline+bounds.Bottom);
                    picture.Reserve(contour.PointCount);
                    drawn.AddPath(contour,x-left,baseline-top);
                }
                else if(bytes[i]!=0x20)throw Invalid("Contour de glyphe WMF indisponible.");
                x+=advances[i];
            }
            characters+=length;
            if(update)picture.UpdateTextPosition(new((int)Math.Round(x),origin.Y));
            if(drawn.IsEmpty)return;
            string svg=drawn.ToSvgPathData();
            if(svg.Length>512_000-outlineBytes)throw Invalid("Budget de contours texte WMF dépassé.");
            outlineBytes+=svg.Length;
            if(!WmfRgb(BackgroundColor,out uint background))throw Invalid("Couleur de fond du texte WMF hors profil.");
            outlines.Add(new(svg,rgb,picture.Order,logical.Family,resolution.UsedFamily,simulated)
            {
                Clip=(options&4)!=0?rect:null,
                Background=(options&2)!=0?rect:Transparent?null:
                    new(start-left,baseline+font.Metrics.Ascent-top,width,font.Metrics.Descent-font.Metrics.Ascent),
                BackgroundRgb=background
            });
        }

        static char WmfCharacter(byte value)=>value is >=0x80 and <0xa0?
            "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008dŽ\u008f\u0090‘’“”•–—˜™š›œ\u009džŸ"[value-0x80]:(char)value;

        static string? Compatible(string family)=>family.ToUpperInvariant() switch
        {
            "TIMES NEW ROMAN"=>"Liberation Serif","ARIAL"=>"Liberation Sans","COURIER NEW"=>"Liberation Mono",_=>null
        };

        unsafe ushort[] ReadSymbolNames(FontResolution resolution,ReadOnlySpan<byte> bytes)
        {
            var data=resolution.Data??throw Invalid("Face symbolique WMF sans instantané.");
            fixed(byte* pointer=data.Bytes)
            {
                using var blob=new HarfBuzzSharp.Blob((nint)pointer,data.Bytes.Length,HarfBuzzSharp.MemoryMode.Duplicate);
                using var face=new HarfBuzzSharp.Face(blob,data.Index);
                using var font=new HarfBuzzSharp.Font(face);
                font.SetFunctionsOpenType();
                var glyphs=new ushort[bytes.Length];
                for(int i=0;i<bytes.Length;i++)
                {
                    token.ThrowIfCancellationRequested();
                    if(LegacySymbols.PostScriptGlyphName(bytes[i]) is not {} name||
                        !font.TryGetGlyphFromName(name,out uint glyph)||glyph==0||glyph>=face.GlyphCount||glyph>ushort.MaxValue)
                        throw Invalid($"Glyphe Adobe Symbol indisponible pour l’octet 0x{bytes[i]:X2}.");
                    glyphs[i]=(ushort)glyph;
                }
                return glyphs;
            }
        }

        static bool Printable(ReadOnlySpan<byte> bytes)
        {
            foreach(byte value in bytes)if(value is <0x20 or >0x7e)return false;
            return true;
        }

        public void Dispose()=>faces.Dispose();
    }
}
