using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Text;
using Windows.Foundation;
using Windows.UI;

namespace LanPin.Desktop;

public sealed partial class MainWindow
{
    // Layout dimensions are device-independent pixels. The dock and all three pages share the same left edge.
    const int Unit=8, Inset=Unit*6, Gap=Unit*3;
    static readonly FontFamily Latin=new("Segoe UI Variable Display, Segoe UI");
    static readonly FontFamily Digits=new("Consolas");
    readonly Image panorama=new(){Stretch=Stretch.Fill, IsHitTestVisible=false};
    readonly Border wash=new(){IsHitTestVisible=false};
    readonly StackPanel dockActions=Horizontal(12);
    readonly TextBlock elapsed=Number("00:00:00",19),counter=Number("0",17);
    readonly System.Diagnostics.Stopwatch connectedTime=new();
    readonly TextBlock drawerHeading=Heading("加入世界",24);
    readonly List<Button> tabs=[];
    readonly List<TextBlock> tabLabels=[];
    readonly Dictionary<Slider,TextBlock> values=[];
    readonly Border activeMarker=new(){Height=3,Width=20,CornerRadius=new(1.5),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom};
    readonly StackPanel liveInfo=Horizontal(16);
    readonly StackPanel idleStatus=Horizontal(8);
    readonly Button accessButton=new();
    readonly StackPanel routeSketch=Horizontal(6);
    readonly SolidColorBrush accent=new(Microsoft.UI.Colors.SteelBlue);
    readonly SolidColorBrush muted=new(Microsoft.UI.Colors.SlateGray);

    readonly Grid dock=new();
    int pageIndex;
    string? activeArtwork;
    static readonly (string Key, string Label)[] Scenes = [
        ("sunrise", "晨光"), ("noon", "晴昼"), ("sunset", "落日"), ("night", "星夜")
    ];
    readonly List<Border> sceneBorders = [];
    internal void ChooseScene(string key)
    {
        if (!Scenes.Any(scene => scene.Key == key)) return;
        wallpaperGeneration++;
        photo = null;
        WallpaperImage.Source = null;
        appearance = appearance with { Wallpaper = null, BuiltInScene = key };
        ApplyAppearance();
        SaveAppearance();
    }
    Grid SceneChoices()
    {
        var choices = Columns(Star, Star, Star, Star);
        choices.ColumnSpacing = 8;
        foreach (var (key, label) in Scenes)
        {
            var preview = new Image {
                Source = new BitmapImage { DecodePixelWidth = 260, UriSource = new Uri($"ms-appx:///Assets/Taiga/{key}.png") },
                Height = 46, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var outline = new Border { Child = preview, CornerRadius = new(6), BorderThickness = new(2) };
            sceneBorders.Add(outline);
            var caption = Text(label, 12);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            var stack = Stack(outline, caption);
            stack.Spacing = 4;
            var button = Action(label, (_,_) => ChooseScene(key));
            button.Content = stack;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(1);
            button.MinWidth = 0;
            button.Height = 80;
            Name(button, "针叶林 · " + label);
            Column(choices, button, sceneBorders.Count - 1);
        }
        return choices;
    }
    void RefreshSceneChoice()
    {
        string? selected = appearance.Wallpaper == null ? CurrentScene : null;
        for (int i = 0; i < sceneBorders.Count; i++)
            sceneBorders[i].BorderBrush = Scenes[i].Key == selected ? accent : null;
        WallpaperName.Text = appearance.Wallpaper != null ? "自定义图片已保存在本机" :
            selected == null ? "支持拖入 PNG、JPG 或 BMP" :
            "针叶林 · " + Scenes.First(item => item.Key == selected).Label;
    }
    internal string ClockText=>elapsed.Text;
    internal string SessionTime {
        get {
            TimeSpan dt=connectedTime.Elapsed;
            return $"{(long)dt.TotalHours:00}:{dt.Minutes:00}:{dt.Seconds:00}";
        }
    }
    internal string CountText=>counter.Text;
    internal bool IsTiming=>connectedTime.IsRunning;
    internal bool DockFits {
        get {
            double left=tabs[^1].TransformToVisual(dock).TransformPoint(new Point(tabs[^1].ActualWidth,0)).X;
            double right=dockActions.TransformToVisual(dock).TransformPoint(new Point(0,0)).X;
            return left+8<=right && right+dockActions.ActualWidth<=dock.ActualWidth+1;
        }
    }
    static StackPanel Horizontal(double gap)=>new(){Spacing=gap,Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    static TextBlock Number(string value,int size)=>new(){Text=value,FontFamily=Digits,FontSize=size,VerticalAlignment=VerticalAlignment.Center};
    static TextBlock Heading(string value,int size)
    {
        var t=Text(value,size);t.FontFamily=new FontFamily("ms-appx:///Assets/HarmonyOS_Sans_SC_Bold.ttf#HarmonyOS Sans SC");t.FontWeight=FontWeights.SemiBold;return t;
    }
    // Only these fixed vector paths are used to create the 24-unit icons.
    static Viewbox Line(string glyph,int size=18,Brush? ink=null)
    {
        string d=glyph switch {
            "\uE80F"=>"M3 10 L12 3 21 10 V20 H15 V14 H9 V20 H3 Z",
            "\uE8B7"=>"M2 7 V5 Q2 4 4 4 H9 L12 7 H20 Q22 7 22 9 V18 Q22 20 20 20 H4 Q2 20 2 18 Z M2 10 H22",
            "\uE790"=>"M12 2 C6 2 2 6 2 12 C2 18 7 22 12 22 C15 22 15 19 14 18 C13 16 14 14 16 14 H18 C25 14 22 2 12 2 Z M7 12 H7.5 M10 7.8 H10.5 M15 7.8 H15.5",
            "\uE82D"=>"M12 6 Q8 3 2 5 V19 Q8 17 12 20 Q16 17 22 19 V5 Q16 3 12 6 V20",
            "\uE9D5"=>"M4 4 Q4 2 6 2 H18 Q20 2 20 4 V20 Q20 22 18 22 H6 Q4 22 4 20 Z M8 8 H16 M8 12 H16 M8 16 H13",
            "\uE898"=>"M13 3 H20 V21 H13 M3 12 H15 M10 7 L15 12 10 17",
            "\uE71A"=>"M5 5 H19 V19 H5 Z",
            "\uE768"=>"M6 3 L21 12 6 21 Z",
            "\uE946"=>"M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M12 11 V17 M12 7 V7.4",
            "\uE839"=>"M2 9 Q12 0 22 9 M5 13 Q12 6.5 19 13 M9 17 Q12 14 15 17 M12 20 V20.3",
            "\uE7F8"=>"M2 5 Q2 4 4 4 H20 Q22 4 22 6 V15 Q22 16 21 16 H3 Q2 16 2 15 Z M12 16 V20 M7 20 H17",
            "\uE753"=>"M3 4 H21 V10 H3 Z M3 14 H21 V20 H3 Z M7 7 H8 M7 17 H8",
            _=>throw new ArgumentException(nameof(glyph))
        };
        var path=(Microsoft.UI.Xaml.Shapes.Path)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            $"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{d}' Stroke='{ThemeInk}' StrokeThickness='1.8' StrokeLineJoin='Round' StrokeStartLineCap='Round' StrokeEndLineCap='Round'/>");
        if(ink!=null)path.Stroke=ink;
        var box=new Canvas{Width=24,Height=24};box.Children.Add(path);
        return new Viewbox{Width=size,Height=size,Child=box,VerticalAlignment=VerticalAlignment.Center};
    }
    const string ThemeInk="{ThemeResource TextFillColorPrimaryBrush}";
    static void Column(Grid g,FrameworkElement el,int index){Grid.SetColumn(el,index);g.Children.Add(el);}
    static Grid Columns(params GridLength[] sizes)
    {var grid=new Grid{ColumnSpacing=Gap};foreach(var size in sizes)grid.ColumnDefinitions.Add(new(){Width=size});return grid;}
    static void Name(DependencyObject element,string name)=>AutomationProperties.SetName(element,name);
    static StackPanel WithIcon(string icon,string label,int size=15)
    {
        bool primary=icon=="\uE768"||icon=="\uE946";
        var p=Horizontal(8);p.Children.Add(Line(icon,size+2,primary?Brush("#402B1D"):null));
        var t=Text(label,size);if(primary)t.Foreground=Brush("#402B1D");t.VerticalAlignment=VerticalAlignment.Center;p.Children.Add(t);return p;
    }
    void LabelButton(Button button,string glyph,string label)
    {button.Content=WithIcon(glyph,label);Name(button,label);}
    internal void PickRole(bool wantToJoin)
    {
        if(!running && joiner!=wantToJoin)SetRole(wantToJoin);
        OpenConnectionDrawer();
    }
    void BuildDesktop()
    {
        foreach(var b in new[]{HomeButton,accessButton,StartButton,StopButton,HomeStop,DetectButton,RefreshButton,CopyButton,WorldsButton})WireButtonMotion(b);
        foreach(var box in new[]{AddressBox,PortBox,PinBox,ManualBox,ShareBox,logs})box.FontFamily=Digits;
        foreach(var box in new[]{AddressBox,PortBox,PinBox,ManualBox,ShareBox})box.FontSize=15;
        Root.Children.Insert(3,panorama); Root.Children.Insert(4,wash);
        var desk=Rows(Star,GridLength.Auto);
        desk.Padding=new Thickness(Inset,16,Inset,40);desk.RowSpacing=Gap;desk.MaxWidth=1648;
        Drawer.Content=desk;
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(pages,true);
        pages.Children.Add(home);pages.Children.Add(settings);pages.Children.Add(guide);Row(desk,pages,0);
        var hero=Columns(Star,GridLength.Auto);hero.VerticalAlignment=VerticalAlignment.Bottom;
        var product=Text("Minecraft Java",18);product.FontFamily=Latin;product.FontWeight=FontWeights.SemiBold;product.Foreground=muted;
        StateTitle.FontSize=56;StateTitle.FontFamily=new("ms-appx:///Assets/HarmonyOS_Sans_SC_Bold.ttf#HarmonyOS Sans SC");StateTitle.FontWeight=FontWeights.Bold;
        StateHint.FontSize=15;StateHint.Foreground=muted;
        var left=Stack(product,StateTitle,StateHint);left.Spacing=6;Column(hero,left,0);
        TopStatus.Foreground=muted;TopStatus.FontSize=15;TopStatus.VerticalAlignment=VerticalAlignment.Center;
        var statusIcon=Line("\uE839",17,muted);idleStatus.Children.Add(statusIcon);idleStatus.Children.Add(TopStatus);
        idleStatus.HorizontalAlignment=HorizontalAlignment.Right;
        PathText.FontSize=16;PathText.VerticalAlignment=VerticalAlignment.Center;
        liveInfo.Children.Add(routeSketch);liveInfo.Children.Add(PathText);liveInfo.Children.Add(elapsed);
        liveInfo.HorizontalAlignment=HorizontalAlignment.Right;
        var right=Stack(idleStatus,liveInfo);right.VerticalAlignment=VerticalAlignment.Bottom;right.Spacing=12;right.Margin=new(0,0,4,8);
        Column(hero,right,1);home.Children.Add(hero);
        var nav=Horizontal(8);nav.HorizontalAlignment=HorizontalAlignment.Left;nav.Margin=new(-12,0,0,0);
        void Tab(string glyph,string title,RoutedEventHandler handler)
        {
            var button=Action(title,handler);button.Style=(Style)Application.Current.Resources["QuietButtonStyle"];button.Height=48;button.Padding=new(12,0,12,0);
            var body=WithIcon(glyph,title,16);Name(button,title);ToolTipService.SetToolTip(button,title);
            tabs.Add(button);tabLabels.Add((TextBlock)body.Children[1]);
            if(title=="存档")body.Children.Add(counter);
            var wrap=new Grid{Height=44};wrap.Children.Add(body);button.Content=wrap;nav.Children.Add(button);
        }
        Tab("\uE80F","联机",(_,_)=>ShowPage(0));Tab("\uE8B7","存档",(_,_)=>OpenWorlds());
        Tab("\uE790","外观",(_,_)=>ShowPage(1));Tab("\uE82D","指南",(_,_)=>ShowPage(2));
        Tab("\uE9D5","日志",(_,_)=>logOverlay.Visibility=Visibility.Visible);
        activeMarker.Background=accent;
        dock.ColumnDefinitions.Add(new(){Width=Star});dock.ColumnDefinitions.Add(new(){Width=GridLength.Auto});dock.ColumnSpacing=16;
        Column(dock,nav,0);Column(dock,dockActions,1);Row(desk,dock,1);
        HomeButton.MinWidth=144;HomeButton.Style=(Style)Application.Current.Resources["MacaronPrimaryButtonStyle"];
        HomeButton.Click+=(_,_)=>PickRole(true);accessButton.Click+=(_,_)=>PickRole(false);
        HomeStop.Click+=async(_,_)=>await StopAsync();WorldsButton.Click+=(_,_)=>OpenWorlds();
        LabelButton(accessButton,"\uE898","接入存档");LabelButton(HomeStop,"\uE71A","断开连接");LabelButton(WorldsButton,"\uE8B7","查看存档");
        foreach(var button in new[]{HomeStop,WorldsButton,accessButton,HomeButton})
        {
            button.Height=48;button.Padding=new(16,0,16,0);button.CornerRadius=new(24);button.BorderThickness=new(0);dockActions.Children.Add(button);
        }
        accessButton.Background=Brush("#54202F3D");
        LabelButton(HomeButton,"\uE768","加入世界");
        UpdateWorldCount();RefreshLiveStatus();
        Root.SizeChanged+=(_,e)=>{
            bool narrow=e.NewSize.Width<1040;
            desk.Padding=new Thickness(narrow?32:Inset,16,narrow?32:Inset,narrow?32:40);
            foreach(var label in tabLabels)label.Visibility=e.NewSize.Width<900?Visibility.Collapsed:Visibility.Visible;
            Drawer.OpenPaneLength=Math.Min(520,Math.Max(0,e.NewSize.Width));
            StateTitle.FontSize=narrow?40:56;
        };
    }
    void ApplyPage()
    {
        dockActions.Visibility=pageIndex==0?Visibility.Visible:Visibility.Collapsed;
        if(activeMarker.Parent is Grid previous)previous.Children.Remove(activeMarker);
        int selected=pageIndex==0?0:pageIndex+1;
        ((Grid)tabs[selected].Content).Children.Add(activeMarker);
        for(int i=0;i<tabs.Count;i++){
            var on=i==selected;tabLabels[i].FontWeight=on?FontWeights.Bold:FontWeights.Normal;
            tabs[i].Opacity=on || pageIndex==0 ? 1 : .78;
        }
        PaintBackground();
    }
    string CurrentScene => appearance.BuiltInScene ?? (IsDark ? "night" : appearance.Palette switch
    {
        "Dusk" => "sunrise",
        "Slate" => "noon",
        _ => "sunset"
    });

    void PaintBackground()
    {
        bool dark=IsDark;bool picture=photo!=null;
        var scene = CurrentScene;
        if (!picture && activeArtwork != scene)
        {
            activeArtwork = scene;
            panorama.Source = new BitmapImage(new Uri($"ms-appx:///Assets/Taiga/{scene}.png"));
        }
        panorama.Stretch = appearance.FitInside ? Stretch.Uniform : Stretch.UniformToFill;
        panorama.Visibility = picture ? Visibility.Collapsed : Visibility.Visible;
        panorama.Opacity = appearance.DesktopGlass ? .78 + .275 * appearance.WallpaperBlend : 1;
        var homeTheme = pageIndex <= 1 ? ElementTheme.Dark : ElementTheme.Default;
        titleRegion.RequestedTheme = homeTheme;
        home.RequestedTheme = homeTheme;
        dock.RequestedTheme = homeTheme;
        if (pageIndex <= 1)
        {
            // Keep the middle of the scene clear. Only the two control areas need shading.
            var shade = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
            void Stop(double position, byte opacity)
            {
                shade.GradientStops.Add(new GradientStop {
                    Offset = position, Color = Color.FromArgb(opacity, 7, 16, 25)
                });
            }
            Stop(0, 192);
            Stop(.115, pageIndex == 1 ? (byte)151 : (byte)36);
            Stop(.24, pageIndex == 1 ? (byte)59 : (byte)0);
            Stop(.49, 0);
            Stop(.71, 131);
            Stop(.87, 209);
            Stop(1, 232);
            wash.Background = shade;
            accent.Color = Brush(scene switch {
                "sunrise" => "#FFE1A3", "noon" => "#ABE8EC",
                "night" => "#ADCEFF", _ => "#FFC694"
            }).Color;
            muted.Color = Brush("#E4EDF2").Color;
            if (pageIndex == 1)
            {
                muted.Color = Brush(dark ? "#D4E2EA" : "#425369").Color;
                accent.Color = Brush("#AEDBFF").Color;
            }
            return;
        }

        var surface = Brush(dark ? "#101B2B" : appearance.Palette == "Dusk" ? "#FFF5ED" : "#EDF4FA").Color;
        wash.Background = new SolidColorBrush(Color.FromArgb(215, surface.R, surface.G, surface.B));
        accent.Color = Brush(dark ? "#A6CDF2" : "#315F88").Color;
        muted.Color = Brush(dark ? "#BCCDE0" : "#475E78").Color;
    }
    void RefreshLiveStatus()
    {
        bool up=connectedTime.IsRunning;
        idleStatus.Visibility=up?Visibility.Collapsed:Visibility.Visible;
        liveInfo.Visibility=up?Visibility.Visible:Visibility.Collapsed;
        StateHint.Visibility=running?Visibility.Visible:Visibility.Collapsed;
        elapsed.Text=SessionTime;
        routeSketch.Children.Clear();
        if(!up)return;
        void AddNode(string glyph){var icon=Line(glyph,18,accent);routeSketch.Children.Add(icon);}
        void AddLink()=>routeSketch.Children.Add(new Border{Width=22,Height=2,Background=accent,VerticalAlignment=VerticalAlignment.Center});
        AddNode("\uE7F8");AddLink();
        if(PathText.Text.Contains("中继")){AddNode("\uE753");AddLink();}
        AddNode("\uE7F8");
    }
    void UpdateValues()
    {
        foreach(var (slider,label) in values)label.Text=slider==BlurSlider?$"{slider.Value:0} px":$"{slider.Value:0%}";
    }
    FrameworkElement SliderWithValue(Slider slider)
    {
        string title=(string)slider.Header;slider.Header=null;Name(slider,title);
        var label=Number("",15);label.Foreground=accent;values[slider]=label;
        var row=Columns(Star,GridLength.Auto);Column(row,Text(title,14),0);Column(row,label,1);
        var wrap=Stack(row,slider);wrap.Spacing=0;return wrap;
    }
    static ScrollViewer Scroller(FrameworkElement content)
    {
        var scroller=new ScrollViewer{Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        content.HorizontalAlignment=HorizontalAlignment.Left;content.Margin=new Thickness(0,4,0,8);
        scroller.SizeChanged+=(_,e)=>content.Width=Math.Max(1,e.NewSize.Width-16);
        return scroller;
    }
    void BuildOptions(Button choose,Button reset)
    {
        var theme=Stack(Heading("显示",20),ThemeChoice,GlassToggle,MaterialStatus);
        MaterialStatus.Foreground=muted;WallpaperName.Foreground=muted;
        var files=Horizontal(8);files.Children.Add(choose);files.Children.Add(reset);choose.Style=(Style)Application.Current.Resources["DefaultButtonStyle"];
        var source = Text("针叶林光影 · ashie404 · CC BY 4.0", 11);
        source.Foreground = muted;
        var background=Stack(Heading("背景图片",20),SceneChoices(),source,files,WallpaperName,FitCheck);
        background.Spacing=8;
        var details=Stack(Heading("透明度与动效",20),SliderWithValue(BlendSlider),SliderWithValue(BlurSlider),SliderWithValue(ShadeSlider),SliderWithValue(PanelSlider),MotionCheck);
        var columns=Columns(Star,Star);columns.ColumnSpacing=16;
        var first=Stack(Card(theme),Card(background));var second=Card(details);second.VerticalAlignment=VerticalAlignment.Top;
        Column(columns,first,0);Column(columns,second,1);
        var heading=Heading("外观",32);heading.Foreground=Brush("#FFFFFF");
        var all=Stack(heading,columns);settings.Children.Add(Scroller(all));
    }
    void BuildGuide()
    {
        Border Step(string number,string title,string tip){
            var label=Number(number,18);label.Foreground=accent;
            var body=Text(tip,15);body.Foreground=muted;body.LineHeight=25;
            var text=Stack(label,Heading(title,20),body);text.Spacing=12;return Card(text);
        }
        var steps=Columns(Star,Star,Star);steps.ColumnSpacing=16;
        Column(steps,Step("01","加入方生成信息","点“加入世界”，选好连接方式，把生成的完整分享信息私发给存档接入方。"),0);
        Column(steps,Step("02","存档接入方连接","在存档所在网络点“接入存档”，填入对方发来的信息。游戏里选择“对局域网开放”，并保持世界运行。"),1);
        Column(steps,Step("03","加入局域网世界","在多人游戏列表选带〈LanPin〉前缀的世界。未显示时，打开“存档”，复制备用地址直接连接。"),2);
        var list=Stack(Heading("连接方式",20));
        void Entry(string mode,string hops,string condition){
            var line=Columns(new(148),new(144),Star);Column(line,Text(mode,15),0);
            var n=Horizontal(8);n.Children.Add(Number(hops,16));n.Children.Add(Text("个中继节点",14));Column(line,n,1);
            var hint=Text(condition,14);hint.Foreground=muted;Column(line,hint,2);list.Children.Add(line);
        }
        Entry("自动连接","0 / 1","需自建协调服务。先尝试 IPv4 打洞，建连前失败时转入加密中继。");
        Entry("仅使用加密中继","1","需自建协调服务。游戏流量经该服务器转发。");
        Entry("直接连接","0","双方地址可达。公网 IPv4 通常需端口映射，IPv6 需允许入站连接。");
        var foot=Text("游戏版本和模组需兼容，双方请使用不同的玩家身份。中途断线后需重新连接。",14);foot.Foreground=muted;
        guide.Children.Add(Scroller(Stack(Heading("联机指南",32),steps,Card(list),foot)));
    }
}
