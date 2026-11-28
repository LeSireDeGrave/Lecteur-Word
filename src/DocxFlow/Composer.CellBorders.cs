using SkiaSharp;

namespace LecteurWord.Flow;

public static partial class Composer
{
    readonly record struct BorderEdge(float Axis,float Start,float End,LayoutBorder? Border);

    static void DrawCollapsedCellBorders(SKCanvas canvas,SKPaint paint,IEnumerable<PageCell> cells)
    {
        Draw(true,cells.SelectMany(cell=>new BorderEdge[]
        {
            new(cell.Y,cell.X,cell.X+cell.Width,cell.Borders.Top),
            new(cell.Y+cell.Height,cell.X,cell.X+cell.Width,cell.Borders.Bottom)
        }));
        Draw(false,cells.SelectMany(cell=>new BorderEdge[]
        {
            new(cell.X,cell.Y,cell.Y+cell.Height,cell.Borders.Left),
            new(cell.X+cell.Width,cell.Y,cell.Y+cell.Height,cell.Borders.Right)
        }));

        void Draw(bool horizontal,IEnumerable<BorderEdge> edges)
        {
            static float Grid(float value)=>MathF.Round(value,3);
            foreach(var group in edges.Where(e=>e.Border is {Width:>0}&&Grid(e.End)>Grid(e.Start)).GroupBy(e=>Grid(e.Axis)))
            {
                var sorted=group.Select(edge=>edge with{Start=Grid(edge.Start),End=Grid(edge.End)}).OrderBy(e=>e.Start).ToArray();
                var scores=sorted.Select(e=>Score(e.Border!)).ToArray();
                var active=new SortedSet<int>(Comparer<int>.Create((a,b)=>
                {
                    int comparison=scores[a].CompareTo(scores[b]);
                    return comparison!=0?comparison:b.CompareTo(a);
                }));
                var endQueue=new PriorityQueue<int,float>();
                float[] boundaries=sorted.SelectMany(edge=>new[]{edge.Start,edge.End}).Distinct().Order().ToArray();
                int next=0;
                LayoutBorder? last=null;
                float lastStart=0,lastEnd=0;
                for(int i=0;i+1<boundaries.Length;i++)
                {
                    float start=boundaries[i],end=boundaries[i+1];
                    while(next<sorted.Length&&sorted[next].Start<=start)
                    {
                        active.Add(next);
                        endQueue.Enqueue(next,sorted[next].End);
                        next++;
                    }
                    while(endQueue.TryPeek(out int finished,out float until)&&until<=start)
                    {
                        endQueue.Dequeue();
                        active.Remove(finished);
                    }
                    var winner=active.Count==0?null:sorted[active.Max].Border;
                    if(winner!=last||lastEnd!=start)
                    {
                        Flush();
                        last=winner;
                        lastStart=start;
                    }
                    lastEnd=end;
                }
                Flush();

                void Flush()
                {
                    if(last is null)return;
                    if(horizontal)DrawBorder(canvas,paint,last,lastStart,group.Key,lastEnd,group.Key);
                    else DrawBorder(canvas,paint,last,group.Key,lastStart,group.Key,lastEnd);
                }
            }
        }

        static (float Weight,int Precedence,int Brightness,int GreenBlue,int Green) Score(LayoutBorder border)
        {
            // The table readers qualify single, double, dotted and dashed strokes.
            int precedence=border.Style switch{"double"=>3,"dotted"=>4,"dashed"=>5,_=>1};
            float weight=border.Style is "dotted" or "dashed"?1:border.Width*8*precedence;
            var color=SKColor.Parse("#"+border.Color);
            return (weight,precedence,-color.Red-2*color.Green-color.Blue,-2*color.Green-color.Blue,-color.Green);
        }
    }
}
