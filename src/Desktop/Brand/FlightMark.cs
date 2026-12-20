using System.Windows.Media.Animation;
using System.Xml.Linq;
using Shape = System.Windows.Shapes.Path;

namespace GamePilot;
partial class Shell
{
    // Only animate this lockup. The page, artwork, and click targets remain stationary.
    sealed class FlightMark : Viewbox
    {
        static readonly Dictionary<string,Geometry> paths = LoadPaths();
        readonly List<Action<double>> tracks = [];
        const int DurationMs=640;
        static readonly DependencyProperty TimeProperty=DependencyProperty.Register(
            "FlightTime",typeof(double),typeof(FlightMark),new PropertyMetadata(0d,
                (sender,e)=>((FlightMark)sender).Sample((double)e.NewValue)));
        readonly Canvas stage = new() { Width=384,Height=112,ClipToBounds=true };
        static Dictionary<string,Geometry> LoadPaths()
        {
            using var data=typeof(FlightMark).Assembly.GetManifestResourceStream("GamePilot.mark.svg")!;
            return XDocument.Load(data).Root!.Elements().Where(e=>e.Name.LocalName=="path")
                .ToDictionary(e=>e.Attribute("id")!.Value,e=>{
                    var geometry=Geometry.Parse(e.Attribute("d")!.Value);
                    geometry.Freeze();
                    return geometry;
                });
        }
        static Shape Part(string name,Brush color) => new() { Data=paths[name],Fill=color };

        static Canvas Build(bool art,string? tint,out Canvas plane)
        {
            var mark=new Canvas { Width=100,Height=100 };
            var arc=Fade(art ? "#FF8662" : "#72FFE3",art ? "#FA2B56" : "#24C3EA");
            arc.EndPoint=new Point(.35,1);
            mark.Children.Add(Part("orbit",tint==null ? arc : Brush(tint)));
            plane=new Canvas { Width=100,Height=100 };
            plane.Children.Add(Part("wing",Brush(tint ?? (art ? "#FFF0DC" : "#F1FCFF"))));
            plane.Children.Add(Part("fold",Brush(tint ?? (art ? "#55E6FF" : "#6985FF"))));
            mark.Children.Add(plane);
            return mark;
        }


        void Track(DependencyObject subject,DependencyProperty property,params (int Time,double Value)[] points)
        {
            tracks.Add(ms=>
            {
                for (int i=1;i<points.Length;i++)
                {
                    var (end,b)=points[i];
                    if (ms>end && i<points.Length-1) continue;
                    var (start,a)=points[i-1];
                    double t=Math.Clamp((ms-start)/(end-start),0,1);
                    double eased=t*(2-t);
                    subject.SetValue(property,a+(b-a)*eased);
                    break;
                }
            });
        }
        static TextBlock Word(bool art,string color)
        {
            var t=Text(art ? "GAMEPILOT" : "GamePilot",art ? 56 : 49,color,true);
            t.FontFamily=art ? PosterFace : DisplayFace;
            t.FontWeight=art ? FontWeights.Normal : FontWeights.Bold;
            t.Height=104;
            t.TextAlignment=TextAlignment.Left;
            t.LineHeight=art ? 72 : 68;
            Canvas.SetLeft(t,116);
            Canvas.SetTop(t,art ? 23 : 21);
            return t;
        }
        public FlightMark(bool art)
        {
            Width=164; Height=46;
            Child=stage;
            if (art)
            {
                foreach(int side in new[]{-1,1})
                {
                    string tint=side<0 ? "#31E5FF" : "#FF315E";
                    var echo=Build(true,tint,out _);
                    var text=Word(true,tint);
                    var layer=new Canvas { Width=384,Height=112,Opacity=0 };
                    Canvas.SetTop(echo,6);
                    layer.Children.Add(echo);
                    layer.Children.Add(text);
                    var move=new TranslateTransform();
                    layer.RenderTransform=move;
                    stage.Children.Add(layer);
                    Track(move,TranslateTransform.XProperty,(0,0),(80,side*8),(144,-side*3),(230,side*14),(355,side*3),(460,0));
                    Track(move,TranslateTransform.YProperty,(0,0),(96,side*2),(219,-side*3),(430,0));
                    Track(layer,OpacityProperty,(0,0),(80,.74),(145,.15),(200,.84),(320,.48),(460,0));
                }
            }
            var main=Build(art,null,out var dart);
            Canvas.SetTop(main,6);
            stage.Children.Add(main);
            var bank=new RotateTransform(0,50,50);
            main.RenderTransform=bank;
            Track(bank,RotateTransform.AngleProperty,(0,0),(115,-10),(260,6),(525,0));
            var launch=new TranslateTransform();
            dart.RenderTransform=launch;
            Track(launch,TranslateTransform.XProperty,(0,0),(120,-7),(240,42),(265,-28),(465,3),(640,0));
            Track(launch,TranslateTransform.YProperty,(0,0),(120,5),(240,-36),(265,23),(465,-2),(640,0));
            Track(dart,OpacityProperty,(0,1),(160,1),(225,0),(275,0),(380,1),(640,1));
            var word=Word(art,art ? "#F3EDE2" : "#F0F7FF");
            stage.Children.Add(word);
            if (art)
            {
                // A single moving chromatic band, clipped to the wordmark alone.
                var flash=Word(true,"#7BF1FF");
                var band=new RectangleGeometry(new Rect(0,0,275,12));
                var scan=new TranslateTransform();
                band.Transform=scan;
                flash.Clip=band;
                flash.Opacity=0;
                stage.Children.Add(flash);
                var jump=new TranslateTransform();
                flash.RenderTransform=jump;
                Track(scan,TranslateTransform.YProperty,(0,0),(155,25),(370,58),(550,82));
                Track(jump,TranslateTransform.XProperty,(0,-5),(125,9),(225,-10),(315,6),(500,0));
                Track(flash,OpacityProperty,(0,0),(90,.94),(380,.8),(550,0));
            }
            var trail=new Border { Height=3,Width=88,Opacity=0,Background=Fade("#0034DCFF",art ? "#FF5167" : "#62FFE2") };
            Canvas.SetTop(trail,99);
            var slide=new TranslateTransform();
            trail.RenderTransform=slide;
            stage.Children.Add(trail);
            Track(slide,TranslateTransform.XProperty,(0,42),(240,175),(600,376));
            Track(trail,OpacityProperty,(0,0),(150,1),(445,.95),(590,0));
        }
        public void Play()
        {
            if ((double)GetValue(TimeProperty)>0) return;
            BeginAnimation(TimeProperty,new DoubleAnimation(0,DurationMs,TimeSpan.FromMilliseconds(DurationMs)) {
                FillBehavior=FillBehavior.Stop });
        }

        public void Sample(double ms)
        {
            foreach(var apply in tracks) apply(ms);
        }
    }
}
