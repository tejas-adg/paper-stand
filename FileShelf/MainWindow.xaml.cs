using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Text;
using Windows.UI;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using ShelfCatalog;

namespace FileShelf;

public sealed partial class MainWindow : Window
{
    private readonly List<ShelfEntry> entries = Catalog.NewStudy();
    private readonly StackPanel shelves = new() { Spacing = 14 };
    private readonly StackPanel preview = new() { Spacing = 9 };
    private TextBlock counter = null!;
    private TextBox search = null!;
    private string scope = "All";
    private ShelfEntry? selected;
    private readonly Dictionary<string, Button> nav = new();
    private readonly Image timber = new() { Stretch = Stretch.UniformToFill, Opacity = .93, IsHitTestVisible = false };
    private readonly Image crest = new() { Width = 43, Height = 43, Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private const string Ink = "34251C", Dim = "644835", Plum = "442D49";
    private static readonly FontFamily Serif = new("Georgia");
    private static readonly FontFamily Sans = new("Segoe UI Variable");

    public MainWindow()
    {
        InitializeComponent();
        Title = "Paperstand"; AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "paperstand.ico"));
        SystemBackdrop = new DesktopAcrylicBackdrop();
        AppWindow.Resize(new SizeInt32(1280, 835));
        Host.RequestedTheme = ElementTheme.Light;
        Setup();
        Closed += (_, _) => ClosePreview(false);
        _ = LoadTimber();
        Refresh();
    }

    private async Task LoadTimber()
    {
        try
        {
            var logoPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "paperstand.png");
            using (var logo = await (await StorageFile.GetFileFromPathAsync(logoPath)).OpenReadAsync())
            {
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(logo);
                crest.Source = bitmap;
            }
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "wood.svg");
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var svg = new SvgImageSource { RasterizePixelWidth = 1600 };
            if (await svg.SetSourceAsync(stream) == SvgImageSourceLoadStatus.Success) timber.Source = svg;
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
    }

    private void Setup()
    {
        var outer = new Grid { Padding = new Thickness(14, 10, 14, 14), RowSpacing = 9 };
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(57) });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(29) });
        Host.Children.Add(outer);

        var header = new Grid { ColumnSpacing = 18 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(306) });
        var word = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 13, VerticalAlignment = VerticalAlignment.Center };
        var emblem = crest;
        word.Children.Add(emblem);
        var wordText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        wordText.Children.Add(Label("Paperstand", 24, Ink, true, true));
        wordText.Children.Add(Label("WINDOWS DESK EDITION", 9, Dim, false, true, spacing: 208));
        word.Children.Add(wordText);
        header.Children.Add(word);
        search = new TextBox { PlaceholderText = "Find a file or folder", Height = 36, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(16), Background = CreamAcrylic(), BorderBrush = Brush("44A67E5C"), BorderThickness = new Thickness(1) };
        AutomationProperties.SetName(search, "Find a file or folder");
        search.TextChanged += (_, _) => Refresh();
        Put(header, search, 1);
        outer.Children.Add(header);

        var body = new Grid { ColumnSpacing = 11 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sidebar = new Grid { Padding = new Thickness(13, 16, 13, 13) };
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var menu = new StackPanel { Spacing = 8 };
        menu.Children.Add(Label("THE LIBRARY", 10, Dim, false, true, spacing: 175));
        foreach (var (k, nm, icon) in new[] { ("All", "All items", "▥"), ("Files", "Files", "▤"), ("Folders", "Folders", "▱") })
        {
            var btn = new Button { Content = icon + "   " + nm, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Height = 36, Padding = new Thickness(10, 3, 8, 3), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0), FontSize = 13, Foreground = Brush(Ink) };
            btn.Click += (_, _) => { scope = k; Refresh(); };
            nav[k] = btn;
            menu.Children.Add(btn);
        }
        var line = new Border { Height = 1, Margin = new Thickness(0, 7, 0, 1), Background = Brush("267B5538") };
        menu.Children.Add(MakePreviewButton());
        var demoShelf = MakeDemoShelf();
        if (demoShelf != null) menu.Children.Add(demoShelf);
        menu.Children.Add(line);
        menu.Children.Add(Label("INSPECTOR", 10, Dim, false, true, spacing: 175));
        menu.Children.Add(preview);
        sidebar.Children.Add(menu);
        var foot = Label("LOCAL DESK EDITION\nFiles you choose only", 11, Dim);
        foot.Margin = new Thickness(0, 8, 0, 3);
        Grid.SetRow(foot, 1); sidebar.Children.Add(foot);
        body.Children.Add(new Border { Background = CreamAcrylic(), BorderBrush = Brush("55A47D5E"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = sidebar });

        var pane = new Grid();
        pane.Children.Add(new Border { Background = Gradient("F2D9B1", "D6A675"), CornerRadius = new CornerRadius(13) });
        var grain = new Border { CornerRadius = new CornerRadius(13), Child = timber };
        pane.Children.Add(grain);
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = shelves };
        shelves.Padding = new Thickness(18, 12, 18, 20);
        pane.Children.Add(scroll);
        Put(body, new Border { BorderBrush = Brush("BC9876"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = pane }, 1);
        Grid.SetRow(body,1); outer.Children.Add(body);

        var footer = new Grid { Padding = new Thickness(10, 0, 10, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var mode = Label("●   APPEARANCE PROTOTYPE   /   SAMPLE COLLECTION", 10, Plum, false, true, spacing: 105);
        mode.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(mode);
        counter = Label("", 11, Dim); counter.VerticalAlignment=VerticalAlignment.Center;
        Put(footer, counter, 1);
        Grid.SetRow(footer, 2); outer.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = CreamAcrylic(), Child = footer });
        Grid.SetRow((FrameworkElement)outer.Children[outer.Children.Count-1],2);

        scroll.SizeChanged += (_, e) =>
        {
            int old = columns;
            double width = e.NewSize.Width;
            columns = width < 690 ? 2 : width < 867 ? 3 : 4;
            if (old != columns) Refresh();
        };
    }

    private int columns = 4;
    private void Refresh()
    {
        foreach (var kv in nav)
        {
            bool on = kv.Key == scope;
            kv.Value.Background = Brush(on ? Plum : "10A88053");
            kv.Value.Foreground = Brush(on ? "FFF4E2" : Ink);
        }
        var visible = Catalog.Matching(entries, search?.Text ?? "", scope);
        counter.Text = $"{visible.Count} on shelf";
        shelves.Children.Clear();
        var hero = new StackPanel { Spacing = 2, Margin = new Thickness(4, 0, 0, 1) };
        hero.Children.Add(Label("01   /   YOUR COLLECTION", 10, "755133", false, true, spacing: 190));
        hero.Children.Add(Label("Everything in its place.", 30, Ink, true, true));
        hero.Children.Add(Label("A little bookstore for the files you keep.", 13, Dim));
        shelves.Children.Add(hero);

        if (visible.Count == 0)
        {
            shelves.Children.Add(new Border { Background = CreamAcrylic(), CornerRadius = new CornerRadius(12), Padding = new Thickness(18), Child = Label("Nothing on this shelf matches.", 18, Ink, true) });
        }
        else
        {
            for (int start = 0; start < visible.Count; start += columns)
            {
                var row = new Grid { ColumnSpacing = 14, Margin = new Thickness(10, 0, 10, 0) };
                for (int i=0; i<columns; ++i) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1,GridUnitType.Star) });
                for (int i=0; i<columns && start+i<visible.Count; ++i) Put(row, Card(visible[start+i]), i);
                var shelf = new StackPanel { Spacing = 0 };
                shelf.Children.Add(row);
                var ledge = new Grid { Height = 15, Margin = new Thickness(0, -2, 0, 0), IsHitTestVisible = false };
                ledge.Children.Add(new Border { CornerRadius = new CornerRadius(2, 2, 5, 5), BorderBrush = Brush("6B4935"), BorderThickness = new Thickness(0,0,0,1), Background = Gradient("DBAC74", "855331", "B97945") });
                ledge.Children.Add(new Border { Height = 2, VerticalAlignment = VerticalAlignment.Top, Background = Brush("DFF9D8A4") });
                shelf.Children.Add(ledge);
                shelves.Children.Add(shelf);
            }
        }
        UpdatePreview();
    }

    private Button Card(ShelfEntry e)
    {
        var cardContent = new StackPanel { Margin = new Thickness(9, 8, 9, 8), Spacing = 2 };
        var art = e.Kind == ShelfKind.File ? Cover(e) : Folder(e);
        cardContent.Children.Add(art);
        cardContent.Children.Add(Label(e.Name, 16, Ink, true, true, TextAlignment.Center));
        cardContent.Children.Add(Label(e.StateName, 9, Dim, false, true, TextAlignment.Center, 106));
        var card = new Button
        {
            HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Padding=new Thickness(0), BorderThickness=new Thickness(1), BorderBrush=Brush(selected == e ? "825883" : "558D6141"),
            CornerRadius=new CornerRadius(11), Background=CreamAcrylic(), Content=cardContent
        };
        AutomationProperties.SetName(card, $"{e.Name}, {e.StateName.ToLowerInvariant()}");
        ToolTipService.SetToolTip(card, e.Kind==ShelfKind.Folder ? "Click to open or close" : e.Caption);
        card.Click += (_, _) => { selected=e; e.Toggle(); Refresh(); };
        return card;
    }

    private FrameworkElement Cover(ShelfEntry e)
    {
        var c = new Canvas { Width = 105, Height = 110, HorizontalAlignment = HorizontalAlignment.Center };
        c.Children.Add(Placed(new Border { Width=87, Height=100, Background=Brush("33341F13"), CornerRadius=new CornerRadius(3) }, 14, 8));
        c.Children.Add(Placed(new Border { Width=85, Height=100, Background=Gradient(e.Accent,"3A2927"), BorderBrush=Brush("99895D46"), BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(2, 3, 3, 2) }, 11, 4));
        c.Children.Add(Placed(new Border { Width=4, Height=98, Background=Brush("43302118") },12,5));
        c.Children.Add(Placed(new Border { Width=1, Height=98, Background=Brush("66FFF4D1") },16,5));
        var mast = Label("THE SHELF", 6, "FFF1D6", false, true, spacing: 105);
        c.Children.Add(Placed(mast, 22, 12));
        c.Children.Add(Placed(new Border { Width=60, Height=1, Background=Brush("88FFF1D6") }, 22, 22));
        var headline=Label(e.Name.Replace(" notes","\nnotes").Replace(" hour","\nhour").Replace(" & "," &\n").Replace(" things","\nthings").Replace(" signal","\nsignal"), 14, "FFF5DE",true,true);
        headline.MaxWidth = 66; headline.TextWrapping = TextWrapping.NoWrap; if (e.Mark == "ZIP") headline.FontSize = 12;
        c.Children.Add(Placed(headline, 22, 25));
        foreach(var i in Enumerable.Range(0,4))
        {
            var band=new Border { Width=52-i*7, Height=1, Background=Brush("A6F8DDB6") };
            c.Children.Add(Placed(band, 22, 69+i*3));
        }
        c.Children.Add(Placed(Label(e.Mark, 8,"FFF2CF",false,true,spacing: 110),22,90));
        return c;
    }

    private FrameworkElement Folder(ShelfEntry e)
    {
        var c = new Canvas { Width=133,Height=110, HorizontalAlignment=HorizontalAlignment.Center };
        c.Children.Add(Placed(new Border { Width=114,Height=8,CornerRadius=new CornerRadius(4),Background=Brush("283F2916") },10,96));
        c.Children.Add(Vector("M4 73 L4 15 Q4 9 10 9 L43 9 L53 19 L109 19 Q116 19 116 25 L116 73 Z",Gradient("FAD58D","CC9143"),"956339",9,22));
        if(e.IsOpen)
            c.Children.Add(Vector("M6 72 L12 29 L109 29 L114 72 Z",Gradient("A36536","69432C"),"92592F",9,22));
        if(e.HasContents)
        {
            for(int i=0;i<3;i++)
            {
                int x=28+i*13, y=(e.IsOpen ? 29 : 42) - i*4;
                var paper=new Border { Width=56, Height=e.IsOpen ? 55 : 48, CornerRadius=new CornerRadius(2), Background=Brush(i==0?"D2E2D5":i==1?"F6E2AA":"FFF4D6"), BorderBrush=Brush("AC845E"),BorderThickness=new Thickness(1), RenderTransform=new RotateTransform { Angle=(i-1)*8 }, RenderTransformOrigin=new Point(.5,.6) };
                var lines=new Canvas();for(int j=0;j<3;j++)lines.Children.Add(Placed(new Border {Width=28-j*4,Height=1,Background=Brush("467E6149")},8,8+j*4));
                paper.Child=lines;
                c.Children.Add(Placed(paper,x,y));
            }
        }
        if(e.IsOpen)
        {
            c.Children.Add(Vector("M3 34 L111 34 L117 42 L106 72 Q104 76 99 76 L13 76 Q8 76 7 71 L0 43 Q0 38 3 34 Z",Gradient("FFE2A4","DEA157","F5C878"),"8F6037",10,22));
            c.Children.Add(Placed(new Border { Width=57,Height=1,Background=Brush("DDFEF0BC") },38,63));
            if(!e.HasContents)c.Children.Add(Placed(Label("EMPTY", 7,"F7D6A8",false,true,spacing:140),51,43));
        }
        else
        {
            c.Children.Add(Vector("M2 26 Q2 22 7 22 L109 22 Q115 22 115 28 L115 70 Q115 76 109 76 L8 76 Q2 76 2 71 Z",Gradient("FFE1A0","DB9850","EDB861"),"916037",10,22));
            c.Children.Add(Placed(new Border { Width=88,Height=1,Background=Brush("EAFBE5AE") },23,47));
        }
        var tag=new Border { Width=28,Height=15,CornerRadius=new CornerRadius(2),Background=Brush("FFF0CB"),BorderBrush=Brush("9D744D"),BorderThickness=new Thickness(1),Child=Label(e.Mark,8,Dim,false,true,TextAlignment.Center) };
        ((TextBlock)tag.Child).VerticalAlignment=VerticalAlignment.Center;
        c.Children.Add(Placed(tag,53,76));
        return c;
    }

    private void UpdatePreview()
    {
        preview.Children.Clear();
        if (selected == null)
        {
            preview.Children.Add(Label("Pick an item", 16, Ink, true, true));
            preview.Children.Add(Label("Click a folder to open or close it. Each card describes its state.", 12, Dim));
            return;
        }
        preview.Children.Add(Label(selected.Name, 17, Ink, true, true));
        preview.Children.Add(Label(selected.StateName, 9, Plum, false, true, spacing: 80));
        if (selected.Kind == ShelfKind.Folder && selected.IsOpen)
        {
            if (!selected.HasContents) preview.Children.Add(Label("This folder is empty.", 12, Dim));
            foreach (var x in selected.Children) preview.Children.Add(Label("▤   " + x, 11, Dim));
        }
        else preview.Children.Add(Label(selected.Caption, 12, Dim));
    }

    private static void Put(Grid grid, FrameworkElement item, int col) { Grid.SetColumn(item,col); grid.Children.Add(item); }
    private static T Placed<T>(T e,double x,double y) where T:FrameworkElement { Canvas.SetLeft(e,x);Canvas.SetTop(e,y);return e; }
    private static Microsoft.UI.Xaml.Shapes.Path Vector(string data, Brush fill, string border, double x, double y)
    {
        var p=(Microsoft.UI.Xaml.Shapes.Path)XamlReader.Load($"<Path xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Data=\"{data}\"/>");
        p.Fill=fill;p.Stroke=Brush(border);p.StrokeThickness=1.1;
        return Placed(p,x,y);
    }
    private static TextBlock Label(string value,double size,string color,bool serif=false,bool bold=false,TextAlignment align=TextAlignment.Left,int spacing=0) =>
        new(){Text=value,FontSize=size,Foreground=Brush(color),FontFamily=serif?Serif:Sans,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,TextAlignment=align,CharacterSpacing=spacing};
    private static Color ColorOf(string hex)
    {
        uint n=Convert.ToUInt32(hex,16);
        return Color.FromArgb((byte)(hex.Length==8?n>>24:255),(byte)(n>>16),(byte)(n>>8),(byte)n);
    }
    private static SolidColorBrush Brush(string h)=>new(ColorOf(h));
    private static AcrylicBrush CreamAcrylic()=>new(){TintColor=ColorOf("F9E9D2"),TintOpacity=.55,FallbackColor=ColorOf("F6E5CC")};
    private static LinearGradientBrush Gradient(string a,string b,string? mid=null)
    {
        var g=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        g.GradientStops.Add(new GradientStop{Color=ColorOf(a),Offset=0});
        if(mid!=null)g.GradientStops.Add(new GradientStop{Color=ColorOf(mid),Offset=.62});
        g.GradientStops.Add(new GradientStop{Color=ColorOf(b),Offset=1});
        return g;
    }
}
