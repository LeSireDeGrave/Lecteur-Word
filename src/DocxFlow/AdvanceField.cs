using System.Globalization;
using System.Text.RegularExpressions;

namespace LecteurWord.Flow;

internal readonly record struct AdvanceField(long? Horizontal,long? Vertical,bool AbsoluteX,bool AbsoluteY)
{
    static readonly Regex Syntax=new(@"\A\s*ADVANCE\s+\\([dlruxy])\s*([0-9]{1,4}(?:\.[0-9]{1,3})?)(?:\s+\\([dlruxy])\s*([0-9]{1,4}(?:\.[0-9]{1,3})?))?\s*\z",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    internal static AdvanceField? Read(SemanticDocument model,SemanticField field)
    {
        if(field.Command!="ADVANCE"||!field.StructureVerified||!field.StoredResultIds.IsEmpty||
            !PageFieldSyntax.ValidFlags(model,field)||PageFieldSyntax.Instruction(model,field) is not {Length:<=128} text)return null;
        var match=Syntax.Match(text);
        if(!match.Success)return null;
        long? horizontal=null,vertical=null;
        bool absoluteX=false,absoluteY=false;
        for(int i=1;i<match.Groups.Count&&match.Groups[i].Success;i+=2)
        {
            char axis=char.ToLowerInvariant(match.Groups[i].ValueSpan[0]);
            if(!decimal.TryParse(match.Groups[i+1].ValueSpan,NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out decimal size)||size>1584)return null;
            long position=decimal.ToInt64(decimal.Round(size*TypographySession.EmuPerPoint));
            if(axis is 'l' or 'r' or 'x')
            {
                if(horizontal is not null)return null;
                horizontal=axis=='l'?-position:position;
                absoluteX=axis=='x';
            }
            else
            {
                if(vertical is not null)return null;
                vertical=axis=='u'?-position:position;
                absoluteY=axis=='y';
            }
        }
        return new(horizontal,vertical,absoluteX,absoluteY);
    }
}
