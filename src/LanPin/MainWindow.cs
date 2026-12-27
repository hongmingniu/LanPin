using System.Collections.ObjectModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage.Pickers;
using Windows.UI;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace LanPin.Desktop;
public sealed record WorldItem(string Key,string Title,string Endpoint){public DateTime Seen{get;set;}=DateTime.UtcNow;}
public sealed partial class MainWindow:Window
{
    internal readonly Grid Root=new(){RequestedTheme=ElementTheme.Default};
    internal readonly TextBox AddressBox=new(){Header="加入方 IPv4 / IPv6",PlaceholderText="输入可达的 IP 地址，不含端口"};
    internal readonly ComboBox ConnectionMode=new(){Header="连接方式",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly TextBox ServerBox=new(){Header="协调服务器",PlaceholderText="wss://你的服务器/lanpin/connect"};
    internal readonly PasswordBox AccessBox=new(){Header="服务器访问码",PlaceholderText="仅生成分享的一端需要"};
    internal readonly TextBox ShareBox=new(){Header="完整分享信息",PlaceholderText="等待生成，或粘贴朋友的 LanPin2 分享信息",AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxHeight=112};
    internal readonly TextBlock PathText=Text("IPv4 / IPv6 · 选择可用连接",12);
    internal readonly TextBox PinBox=new(){Header="分享 PIN",PlaceholderText="开始后生成一次性 PIN",IsReadOnly=true};
    internal readonly TextBox PortBox=new(){Header="TCP 端口",Text="38443"};
    internal readonly TextBox ManualBox=new(){Header="手动游戏地址（可选）",PlaceholderText="127.0.0.1:5222",IsEnabled=false};
    internal readonly ComboBox NetworkChoice=new(){Header="本机网络",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly RadioButtons RoleChoice=new(){Header="你的角色",MaxColumns=2};
    internal readonly Button StartButton=new(){Content="生成分享信息",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly Button CopyButton=new(){Content="复制分享信息",IsEnabled=false};
    internal readonly Button StopButton=new(){Content="断开",Visibility=Visibility.Collapsed};
    internal readonly Button HomeButton=new(){MinWidth=144};
    internal readonly Button HomeStop=new(){Content="断开",Visibility=Visibility.Collapsed};
    internal readonly Button WorldsButton=new(){Visibility=Visibility.Collapsed};
    internal readonly Button DetectButton=new(){Content="检测 IPv6"};
    internal readonly Button RefreshButton=new(){Content="刷新网卡"};
    internal readonly TextBlock StateTitle=Text("局域网联机",22),StateHint=Text("分享信息，等待朋友接入",12),TopStatus=Text("未连接",11);
    internal readonly TextBlock RoleHelp=Text("",11),MaterialStatus=Text("",12),WallpaperName=Text("默认背景",12);
    internal readonly SplitView Drawer=new(){DisplayMode=SplitViewDisplayMode.Overlay,PanePlacement=SplitViewPanePlacement.Right,OpenPaneLength=520,CompactPaneLength=0,IsPaneOpen=false,Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),PaneBackground=Brush("#F0EBE5")};
    internal readonly Grid ConnectionPane=new(),WorldPane=new(){Visibility=Visibility.Collapsed};
    internal readonly StackPanel WorldRows=new(){Spacing=16};
    internal readonly TextBlock EmptyWorlds=Text("暂无存档\n连接后，在游戏中选择“对局域网开放”。",15);
    internal readonly Image WallpaperImage=new(){Stretch=Stretch.UniformToFill};
    internal readonly ToggleSwitch GlassToggle=new(){Header="桌面毛玻璃",OnContent="开启",OffContent="关闭"};
    internal readonly CheckBox FitCheck=new(){Content="完整显示背景图片"},MotionCheck=new(){Content="减少动效"};
    internal readonly Slider BlurSlider=new(){Header="背景图模糊",Minimum=0,Maximum=24,StepFrequency=1};
    internal readonly Slider ShadeSlider=new(){Header="磨砂遮罩",Minimum=.2,Maximum=.8,StepFrequency=.01};
    internal readonly Slider BlendSlider=new(){Header="毛玻璃中的背景图混合",Minimum=0,Maximum=.8,StepFrequency=.01};
    internal readonly Slider PanelSlider=new(){Header="抽屉不透明度",Minimum=.4,Maximum=.95,StepFrequency=.01};
    internal readonly ComboBox PaletteChoice=new(){Header="默认色调",HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly List<Border> surfaceCards=[];
    readonly Grid pages=new(),home=new(),settings=new(),guide=new();
    internal readonly ComboBox ThemeChoice=new(){Header="主题",HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly UISettings systemSettings=new();
    bool applyingAppearance;
    internal bool IsDark=>Root.ActualTheme==ElementTheme.Dark;
    internal int EntranceAnimations{get;private set;}
    internal int LastMotionMilliseconds{get;private set;}

    readonly Border baseLayer=new(),veil=new();
    readonly AcrylicBrush paneBrush=new(){TintColor=Color.FromArgb(255,240,235,229),FallbackColor=Color.FromArgb(255,240,235,229)};
    readonly TextBox logs=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap};
    readonly Border logOverlay=new(){Visibility=Visibility.Collapsed,Background=Brush("#F5EFE9"),Padding=new Thickness(28),Margin=new Thickness(20),CornerRadius=new CornerRadius(14)};
    readonly InfoBar toast=new(){IsOpen=false,IsClosable=true,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,MaxWidth=700,Margin=new Thickness(24,0,24,86)};
    readonly List<WorldItem> worlds=[];readonly Dictionary<string,UIElement> rows=[];
    readonly AppearanceStore store;Appearance appearance;PhotoData? photo;
    readonly Microsoft.UI.Dispatching.DispatcherQueueTimer saveTimer,blurTimer,worldTimer;
    readonly List<Button> motionButtons=[];
    internal int MotionButtonCount=>motionButtons.Count;
    readonly TaskCompletionSource loaded=new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool ready,closed,running,stopping,closing,allowClose,joiner=true;
    int wallpaperGeneration;
    Session? session;Task? run;
    internal bool Preview{get;}
    internal Appearance CurrentAppearance=>appearance;
    internal IReadOnlyList<WorldItem> DiscoveredWorlds=>worlds.ToArray();
    internal Task Loaded=>loaded.Task;
    internal NativeFrame Frame{get;}
    public MainWindow():this(new AppearanceStore(),false){}
    internal MainWindow(AppearanceStore store,bool preview)
    {
        this.store=store;Preview=preview;appearance=store.Load();Title="LanPin";
        saveTimer=DispatcherQueue.CreateTimer();saveTimer.Interval=TimeSpan.FromMilliseconds(400);saveTimer.IsRepeating=false;saveTimer.Tick+=(_,_)=>SaveAppearance();
        blurTimer=DispatcherQueue.CreateTimer();blurTimer.Interval=TimeSpan.FromMilliseconds(200);blurTimer.IsRepeating=false;blurTimer.Tick+=async(_,_)=>await RefreshWallpaperAsync();
        worldTimer=DispatcherQueue.CreateTimer();worldTimer.Interval=TimeSpan.FromSeconds(1);worldTimer.Tick+=(_,_)=>{if(connectedTime.IsRunning)elapsed.Text=SessionTime;foreach(var old in worlds.Where(x=>DateTime.UtcNow-x.Seen>TimeSpan.FromSeconds(20)).ToArray())RemoveWorld(old);};
        BuildView();Content=Root;
        if(AppWindow.Presenter is OverlappedPresenter chrome)chrome.SetBorderAndTitleBar(false,false);
        ExtendsContentIntoTitleBar=true;SetTitleBar(titleRegion);
        double scale=NativeFrame.Scale(this);var work=DisplayArea.GetFromWindowId(AppWindow.Id,DisplayAreaFallback.Nearest).WorkArea;
        int width=Math.Min((int)(1200*scale),work.Width-24),height=Math.Min((int)(800*scale),work.Height-24);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(work.X+(work.Width-width)/2,work.Y+(work.Height-height)/2,width,height));
        if(AppWindow.Presenter is OverlappedPresenter presenter){presenter.PreferredMinimumWidth=Math.Min((int)(980*scale),work.Width-24);presenter.PreferredMinimumHeight=Math.Min((int)(680*scale),work.Height-24);}
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory,"Assets","LanPin.ico"));
        Frame=new NativeFrame(this,Root);
        Root.ActualThemeChanged+=(_,_)=>{if(ready&&!applyingAppearance)ApplyAppearance();};
        systemSettings.ColorValuesChanged+=SystemColorsChanged;
        AppWindow.Closing+=async(_,e)=>
        {
            if(allowClose)return;
            if(!running){SaveAppearance();return;}
            e.Cancel=true;if(closing)return;closing=true;await StopAsync();SaveAppearance();allowClose=true;DispatcherQueue.TryEnqueue(Close);
        };
        Closed+=(_,_)=>{closed=true;wallpaperGeneration++;worldTimer.Stop();saveTimer.Stop();blurTimer.Stop();Frame.Dispose();systemSettings.ColorValuesChanged-=SystemColorsChanged;};
        Root.Loaded+=async(_,_)=>
        {
            try{ApplyAppearance();if(appearance.Wallpaper is { } path){photo=await PhotoData.ReadAsync(path);await RefreshWallpaperAsync();}}
            catch{appearance=appearance with{Wallpaper=null};Notify("已保存的背景无法读取，已恢复默认背景。");}
            finally{loaded.TrySetResult();}
        };
        SetAppearanceControls();ApplyAppearance();RefreshNetworks();SetRole(true);ShowPage(0);ready=true;worldTimer.Start();
    }
    readonly Grid titleRegion=new(){Height=44,Margin=new Thickness(0),Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent)};

    static SolidColorBrush Brush(string hex)
    {hex=hex.TrimStart('#');uint n=Convert.ToUInt32(hex,16);return new(Color.FromArgb(hex.Length==8?(byte)(n>>24):(byte)255,(byte)(n>>16),(byte)(n>>8),(byte)n));}
    internal static TextBlock Text(string text,double size=13)=>new(){Text=text,FontSize=size,FontFamily=new FontFamily("ms-appx:///Assets/HarmonyOS_Sans_SC_Regular.ttf#HarmonyOS Sans SC"),TextWrapping=TextWrapping.Wrap};
    static StackPanel Stack(params UIElement[] elements){var s=new StackPanel{Spacing=16};foreach(var e in elements)s.Children.Add(e);return s;}
    Button Action(string label,RoutedEventHandler click,bool primary=false)
    {var b=new Button{Content=label,Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),BorderThickness=new Thickness(0)};if(primary){b.Style=(Style)Application.Current.Resources["MacaronPrimaryButtonStyle"];}b.Click+=click;WireButtonMotion(b);return b;}
    static void Row(Grid grid,FrameworkElement item,int row){Grid.SetRow(item,row);grid.Children.Add(item);}
    static Grid Rows(params GridLength[] lengths){var g=new Grid();foreach(var length in lengths)g.RowDefinitions.Add(new(){Height=length});return g;}
    static GridLength Star=>new(1,GridUnitType.Star);
    Border Card(UIElement content, double padding=24)
    {var card=new Border{Child=content,Padding=new Thickness(padding),CornerRadius=new CornerRadius(16),BorderThickness=new Thickness(0)};surfaceCards.Add(card);return card;}
    void BuildView()
    {
        Root.Children.Add(baseLayer);Root.Children.Add(WallpaperImage);Root.Children.Add(veil);
        var chrome=Rows(new GridLength(44),Star);Root.Children.Add(chrome);Root.Children.Add(logOverlay);Root.Children.Add(toast);
        titleRegion.ColumnDefinitions.Add(new(){Width=Star});titleRegion.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var brand=Horizontal(10);brand.Margin=new(24,0,0,0);
        var mark=new Grid{Width=24,Height=24};foreach(var off in new[]{0,8})mark.Children.Add(new Border{Width=16,Height=16,Margin=new(off,off,0,0),CornerRadius=new(5),BorderThickness=new(1.8),BorderBrush=accent,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top});
        brand.Children.Add(mark);var brandText=Text("LanPin",17);brandText.FontFamily=Latin;brandText.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;brand.Children.Add(brandText);
        var version=Number("1.1",13);version.Foreground=muted;brand.Children.Add(version);titleRegion.Children.Add(brand);
        var caption=new StackPanel{Orientation=Orientation.Horizontal};
        Button Caption(string glyph,string label,RoutedEventHandler action)
        {var b=Action(glyph,action);b.Style=(Style)Application.Current.Resources["QuietButtonStyle"];b.FontFamily=new FontFamily("Segoe MDL2 Assets");b.FontSize=10;b.Width=46;b.Height=44;Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b,label);return b;}
        caption.Children.Add(Caption("\uE921","最小化",(_,_)=>((OverlappedPresenter)AppWindow.Presenter).Minimize()));
        caption.Children.Add(Caption("\uE922","最大化或还原",(_,_)=>{var p=(OverlappedPresenter)AppWindow.Presenter;if(p.State==OverlappedPresenterState.Maximized)p.Restore();else p.Maximize();}));
        caption.Children.Add(Caption("\uE8BB","关闭",(_,_)=>Close()));Grid.SetColumn(caption,1);titleRegion.Children.Add(caption);Row(chrome,titleRegion,0);Row(chrome,Drawer,1);
        BuildDesktop();BuildSettings();BuildGuide();BuildDrawer();
        Drawer.PaneOpened+=(_,_)=>AnimateEntrance(ConnectionPane.Visibility==Visibility.Visible?ConnectionPane:WorldPane,20,0);
        var logGrid=Rows(GridLength.Auto,Star,GridLength.Auto);Row(logGrid,Action("关闭日志",(_,_)=>logOverlay.Visibility=Visibility.Collapsed),0);logs.Margin=new Thickness(0,18,0,18);Row(logGrid,logs,1);Row(logGrid,Text("日志仅保留在内存，分享前请检查地址等个人信息。",11),2);logOverlay.Child=logGrid;
        Root.AllowDrop=true;Root.DragOver+=(_,e)=>{if(e.DataView.Contains(StandardDataFormats.StorageItems))e.AcceptedOperation=DataPackageOperation.Copy;};Root.Drop+=async(_,e)=>{if(!e.DataView.Contains(StandardDataFormats.StorageItems))return;var items=await e.DataView.GetStorageItemsAsync();if(items.Count==1&&items[0] is Windows.Storage.StorageFile file)await ImportWallpaperAsync(file.Path);};
        Root.KeyDown+=(_,e)=>{if(e.Key==Windows.System.VirtualKey.Escape){if(logOverlay.Visibility==Visibility.Visible)logOverlay.Visibility=Visibility.Collapsed;else Drawer.IsPaneOpen=false;}};

    }
    void BuildDrawer()
    {
        var pane=new Grid{Margin=new Thickness(32,24,32,24)};pane.Children.Add(ConnectionPane);pane.Children.Add(WorldPane);Drawer.Pane=pane;
        ConnectionPane.RowDefinitions.Add(new(){Height=GridLength.Auto});ConnectionPane.RowDefinitions.Add(new(){Height=Star});ConnectionPane.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var heading=new Grid();heading.Children.Add(drawerHeading);var close=Action("关闭",(_,_)=>Drawer.IsPaneOpen=false);close.HorizontalAlignment=HorizontalAlignment.Right;heading.Children.Add(close);Row(ConnectionPane,heading,0);
        RoleChoice.Items.Add("加入方");RoleChoice.Items.Add("存档接入方");RoleChoice.SelectionChanged+=(_,_)=>{if(ready&&!running)SetRole(RoleChoice.SelectedIndex==0);};
        DetectButton.Click+=(_,_)=>{AddressBox.Text=FindIpv6();if(AddressBox.Text.Length==0)Notify("未检测到公网 IPv6，可手动填写可达地址。");};CopyButton.Click+=(_,_)=>CopyShare();RefreshButton.Click+=(_,_)=>RefreshNetworks();
        var advanced=Stack(NetworkChoice,RefreshButton,ManualBox);advanced.Spacing=12;
        var expander=new Expander{Header="网络选项",HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=advanced,HorizontalAlignment=HorizontalAlignment.Stretch};
        ConnectionMode.Items.Add("自动连接 · IPv4 打洞优先");ConnectionMode.Items.Add("仅使用加密中继");ConnectionMode.Items.Add("直接连接 · IPv4 / IPv6");ConnectionMode.SelectedIndex=0;
        ConnectionMode.SelectionChanged+=(_,_)=>{if(ready&&!running)UpdateConnectionFields();};
        var fields=Stack(RoleChoice,ConnectionMode,ServerBox,AccessBox,AddressBox,DetectButton,PortBox,PinBox,ShareBox,CopyButton,expander);fields.Margin=new Thickness(0,16,12,16);
        Row(ConnectionPane,new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},1);
        StartButton.MinHeight=44;StartButton.Style=(Style)Application.Current.Resources["MacaronPrimaryButtonStyle"];StartButton.Click+=async(_,_)=>await StartAsync();StopButton.Click+=async(_,_)=>await StopAsync();
        RoleHelp.FontSize=14;var actions=Stack(RoleHelp,StartButton,StopButton);actions.Margin=new Thickness(0,16,0,0);Row(ConnectionPane,actions,2);
        WorldPane.RowDefinitions.Add(new(){Height=GridLength.Auto});WorldPane.RowDefinitions.Add(new(){Height=Star});WorldPane.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var worldHead=new Grid();worldHead.Children.Add(Heading("发现的存档",24));var wc=Action("关闭",(_,_)=>Drawer.IsPaneOpen=false);wc.HorizontalAlignment=HorizontalAlignment.Right;worldHead.Children.Add(wc);Row(WorldPane,worldHead,0);
        var results=new Grid{Margin=new Thickness(0,24,0,18)};EmptyWorlds.VerticalAlignment=VerticalAlignment.Center;results.Children.Add(EmptyWorlds);results.Children.Add(new ScrollViewer{Content=WorldRows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});Row(WorldPane,results,1);
        Row(WorldPane,Stack(Text("在 Minecraft 多人游戏中寻找〈LanPin〉前缀。",12),Action("查看日志",(_,_)=>logOverlay.Visibility=Visibility.Visible)),2);
    }
    void BuildSettings()
    {
        ThemeChoice.ItemsSource=new[]{"跟随系统","浅色","深色"};ThemeChoice.SelectionChanged+=(_,_)=>ReadAppearance();
        PaletteChoice.Items.Add("海盐奶蓝");PaletteChoice.Items.Add("奶油橙");PaletteChoice.Items.Add("晴空蓝");
        var choose=Action("选择背景图片",async(_,_)=>{var picker=new FileOpenPicker();WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));foreach(var type in new[]{".png",".jpg",".jpeg",".bmp"})picker.FileTypeFilter.Add(type);var file=await picker.PickSingleFileAsync();if(file!=null)await ImportWallpaperAsync(file.Path);});
        var reset=Action("恢复默认背景",(_,_)=>ResetWallpaper());
        BuildOptions(choose,reset);
        GlassToggle.Toggled+=(_,_)=>ReadAppearance();PaletteChoice.SelectionChanged+=(_,_)=>ReadAppearance();FitCheck.Click+=(_,_)=>ReadAppearance();MotionCheck.Click+=(_,_)=>ReadAppearance();
        foreach(var slider in new[]{BlendSlider,BlurSlider,ShadeSlider,PanelSlider})slider.ValueChanged+=(_,_)=>ReadAppearance();
    }
    internal void ShowPage(int index)
    {
        Drawer.IsPaneOpen=false;home.Visibility=index==0?Visibility.Visible:Visibility.Collapsed;settings.Visibility=index==1?Visibility.Visible:Visibility.Collapsed;guide.Visibility=index==2?Visibility.Visible:Visibility.Collapsed;
        pageIndex=index;ApplyPage();AnimateEntrance(pages,0,12);
    }
    internal void AnimateEntrance(FrameworkElement element,float x,float y)
    {
        if(!ready||appearance.ReduceMotion){LastMotionMilliseconds=0;return;}
        ElementCompositionPreview.SetIsTranslationEnabled(element,true);var visual=ElementCompositionPreview.GetElementVisual(element);var compositor=visual.Compositor;
        var easing=compositor.CreateCubicBezierEasingFunction(new Vector2(.1f,.9f),new Vector2(.2f,1));var move=compositor.CreateVector3KeyFrameAnimation();move.InsertKeyFrame(0,new Vector3(x,y,0));move.InsertKeyFrame(1,Vector3.Zero,easing);move.Duration=TimeSpan.FromMilliseconds(250);visual.StartAnimation("Translation",move);
        var fade=compositor.CreateScalarKeyFrameAnimation();fade.InsertKeyFrame(0,.86f);fade.InsertKeyFrame(1,1,easing);fade.Duration=TimeSpan.FromMilliseconds(167);visual.StartAnimation("Opacity",fade);EntranceAnimations++;LastMotionMilliseconds=250;
    }
    void WireButtonMotion(Button button)
    {
        if(motionButtons.Contains(button))return;motionButtons.Add(button);
        button.PointerEntered+=(_,_)=>ButtonFade(button,.88f,120);button.PointerExited+=(_,_)=>{ButtonFade(button,1,160);ButtonScale(button,1);};
        button.AddHandler(UIElement.PointerPressedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler((_,_)=>ButtonScale(button,.975f)),true);
        button.AddHandler(UIElement.PointerReleasedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler((_,_)=>ButtonScale(button,1)),true);
    }
    void ButtonFade(Button button,float opacity,int duration)
    {
        if(appearance.ReduceMotion)return;var v=ElementCompositionPreview.GetElementVisual(button);var a=v.Compositor.CreateScalarKeyFrameAnimation();a.InsertKeyFrame(1,opacity);a.Duration=TimeSpan.FromMilliseconds(duration);v.StartAnimation("Opacity",a);
    }
    void ButtonScale(Button button,float scale)
    {
        if(appearance.ReduceMotion)return;var v=ElementCompositionPreview.GetElementVisual(button);v.CenterPoint=new Vector3((float)button.ActualWidth/2,(float)button.ActualHeight/2,0);var a=v.Compositor.CreateVector3KeyFrameAnimation();a.InsertKeyFrame(1,new Vector3(scale,scale,1));a.Duration=TimeSpan.FromMilliseconds(140);v.StartAnimation("Scale",a);
    }
    internal void OpenConnectionDrawer(){ConnectionPane.Visibility=Visibility.Visible;WorldPane.Visibility=Visibility.Collapsed;Drawer.IsPaneOpen=true;}
    internal void OpenWorlds(){ConnectionPane.Visibility=Visibility.Collapsed;WorldPane.Visibility=Visibility.Visible;Drawer.IsPaneOpen=true;}
    internal void SetRole(bool value)
    {
        if(running)return;if(joiner!=value)ShareBox.Text="";joiner=value;RoleChoice.SelectedIndex=value?0:1;
        PinBox.Text="";PinBox.IsReadOnly=value;PinBox.PlaceholderText=value?"开始后生成一次性 PIN":"粘贴加入方给出的完整 PIN";
        AddressBox.Text=value?FindIpv6():"";ManualBox.IsEnabled=!value;DetectButton.Visibility=CopyButton.Visibility=value?Visibility.Visible:Visibility.Collapsed;CopyButton.IsEnabled=false;
        drawerHeading.Text=value?"加入世界":"接入存档";StartButton.Content=value?"生成分享信息":"连接加入方";
        SetState("局域网联机","","未连接");UpdateConnectionFields();
    }
    internal void SetConnectionMode(int index){if(running)return;ConnectionMode.SelectedIndex=index;UpdateConnectionFields();}
    void UpdateConnectionFields()
    {
        bool smart=ConnectionMode.SelectedIndex!=2;
        AddressBox.Visibility=DetectButton.Visibility=PortBox.Visibility=smart?Visibility.Collapsed:Visibility.Visible;
        DetectButton.Visibility=!smart&&joiner?Visibility.Visible:Visibility.Collapsed;
        ServerBox.Visibility=AccessBox.Visibility=smart&&joiner?Visibility.Visible:Visibility.Collapsed;
        ShareBox.Visibility=smart?Visibility.Visible:Visibility.Collapsed;ShareBox.IsReadOnly=joiner;
        PinBox.Visibility=!smart?Visibility.Visible:Visibility.Collapsed;
        RoleHelp.Text=smart?(joiner?"使用自建协调服务器。把生成的完整分享信息私发给存档接入方。":"粘贴加入方发来的分享信息。请在游戏里选择“对局域网开放”。"):(joiner?"将 IP、端口和 PIN 私发给存档接入方。公网 IPv4 通常需要端口映射。":"按加入方发来的信息填写 IP、端口和 PIN。存档需对局域网开放。");
        ShareBox.PlaceholderText=joiner?"生成后在这里显示":"粘贴以 LanPin2 开头的完整信息";
        PathText.Text=smart?(ConnectionMode.SelectedIndex==1?"加密中继":"IPv4 打洞优先 · 不通则中继"):"IPv4 / IPv6 直接连接";
        if(!smart&&joiner&&string.IsNullOrWhiteSpace(AddressBox.Text))AddressBox.Text=FindIpv6() is {Length:>0} v6?v6:(NetworkChoice.SelectedItem as LanInterface)?.Address.ToString()??"";
    }
    void RefreshNetworks()
    {
        if(running)return;string? old=(NetworkChoice.SelectedItem as LanInterface)?.Address.ToString();NetworkChoice.Items.Clear();
        if(Preview)NetworkChoice.Items.Add(new LanInterface("示例以太网",IPAddress.Parse("192.168.10.8"),IPAddress.Parse("255.255.255.0")));
        else
        {
            var preferred=NetworkInterface.GetAllNetworkInterfaces().Where(x=>x.OperationalStatus==OperationalStatus.Up&&x.GetIPProperties().GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork&&!g.Address.Equals(IPAddress.Any))).SelectMany(x=>x.GetIPProperties().UnicastAddresses).Select(x=>x.Address.ToString()).ToHashSet();
            foreach(var nic in LanInterface.All().OrderByDescending(x=>preferred.Contains(x.Address.ToString())))NetworkChoice.Items.Add(nic);
        }
        NetworkChoice.SelectedItem=NetworkChoice.Items.Cast<LanInterface>().FirstOrDefault(x=>x.Address.ToString()==old);if(NetworkChoice.SelectedIndex<0&&NetworkChoice.Items.Count>0)NetworkChoice.SelectedIndex=0;
    }
    string FindIpv6()
    {
        if(Preview)return "";
        var local=(NetworkChoice.SelectedItem as LanInterface)?.Address;
        return NetworkInterface.GetAllNetworkInterfaces().Where(x=>x.OperationalStatus==OperationalStatus.Up).OrderByDescending(x=>local!=null&&x.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(local))).SelectMany(x=>x.GetIPProperties().UnicastAddresses).Select(x=>x.Address).FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetworkV6&&!a.IsIPv6LinkLocal&&!a.IsIPv6Multicast&&!IPAddress.IsLoopback(a)&&(a.GetAddressBytes()[0]&0xe0)==0x20)?.ToString()??"";
    }
    void SetBusy(bool busy)
    {
        RoleChoice.IsEnabled=ConnectionMode.IsEnabled=ServerBox.IsEnabled=AccessBox.IsEnabled=NetworkChoice.IsEnabled=RefreshButton.IsEnabled=PortBox.IsEnabled=StartButton.IsEnabled=DetectButton.IsEnabled=!busy;ShareBox.IsReadOnly=busy||joiner;
        AddressBox.IsReadOnly=busy;PinBox.IsReadOnly=busy||joiner;ManualBox.IsEnabled=!busy&&!joiner;
        StopButton.Visibility=HomeStop.Visibility=busy?Visibility.Visible:Visibility.Collapsed;WorldsButton.Visibility=Visibility.Collapsed;StopButton.IsEnabled=HomeStop.IsEnabled=busy;accessButton.Visibility=busy?Visibility.Collapsed:Visibility.Visible;LabelButton(HomeButton,busy?"\uE946":"\uE768",busy?"连接详情":"加入世界");StartButton.Visibility=busy?Visibility.Collapsed:Visibility.Visible;CopyButton.IsEnabled=busy&&joiner&&(ConnectionMode.SelectedIndex==2?PinBox.Text.Length>0:ShareBox.Text.Length>0);
    }
    internal async Task StartAsync(bool allowPreviewNetworking=false)
    {
        if(running||(Preview&&!allowPreviewNetworking))return;
        try
        {
            if(NetworkChoice.SelectedItem is not LanInterface nic)throw new ArgumentException("请选择本机内网接口。");
            bool smart=ConnectionMode.SelectedIndex!=2,forceRelay=ConnectionMode.SelectedIndex==1,share=joiner;
            string address=AddressBox.Text.Trim().Trim('[',']'),server=ServerBox.Text.Trim(),access=AccessBox.Password;
            SmartOffer? offer=smart&&!share?SmartOffer.Parse(ShareBox.Text):null;
            if(!smart&&(!IPAddress.TryParse(address,out var ip)||ip.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)||ip.Equals(IPAddress.Any)||ip.Equals(IPAddress.IPv6Any)||ip.IsIPv6Multicast||(ip.AddressFamily==AddressFamily.InterNetwork&&ip.GetAddressBytes()[0]>=224)))throw new ArgumentException("请输入可达的加入方 IPv4 / IPv6 地址，不含端口。");
            int port=38443;
            if(!smart&&(!int.TryParse(PortBox.Text,out port)||port is <1024 or >65535))throw new ArgumentException("TCP 端口应在 1024 至 65535 之间。");
            if(smart&&share)
            {
                if(!Uri.TryCreate(server,UriKind.Absolute,out var endpoint)||(endpoint.Scheme!="wss"&&!(endpoint.Scheme=="ws"&&endpoint.IsLoopback))||endpoint.UserInfo.Length>0||endpoint.Query.Length>0||endpoint.Fragment.Length>0)throw new ArgumentException("请填写协调服务器 wss:// 地址；访问码单独填写。");
                if(string.IsNullOrEmpty(access))throw new ArgumentException("请填写协调服务器访问码。存档接入方不需要此访问码。");
                ShareBox.Text="";
            }
            Game? manual=null;
            if(!share&&!string.IsNullOrWhiteSpace(ManualBox.Text))
            {if(!IPEndPoint.TryParse(ManualBox.Text.Trim(),out var ep)||ep.AddressFamily!=AddressFamily.InterNetwork||ep.Port<1||(!nic.Contains(ep.Address)&&!IPAddress.IsLoopback(ep.Address)))throw new ArgumentException("游戏地址应位于所选内网或本机。");manual=new(ep.ToString(),"手动指定的 Java 存档",ep.Address.ToString(),ep.Port);}
            string pin=share?Protocol.NewPin():offer?.Pin??PinBox.Text;Protocol.Pin(pin);PinBox.Text=pin;logs.Text="";ClearWorlds();running=true;stopping=false;SetBusy(true);
            UpdateConnectionFields();SetState(share?"正在生成分享":"正在连接","验证分享信息与加密连接","连接中");
            Session current;
            if(smart)current=new Session(OnLog,_=>{},OnWorld,async ct=>await SmartLink.Connect(share,server,access,offer,pin,nic,forceRelay,text=>_=UiAsync(()=>{ShareBox.Text=text;CopyButton.IsEnabled=true;}),OnLog,ct));
            else current=new Session(OnLog,_=>{},OnWorld);
            session=current;
            run=Task.Run(async()=>
            {
                try{if(share)await current.Share(pin,port,nic);else await current.Join(address,pin,port,nic,manual);}
                catch(Exception ex){if(!stopping)await UiAsync(()=>{var message=ex.GetBaseException().Message;OnLog("连接结束："+message);Notify(message);});}
                finally
                {
                    await current.DisposeAsync();await UiAsync(()=>{if(session!=current)return;session=null;running=false;stopping=false;SetBusy(false);PinBox.Text="";ShareBox.Text="";AccessBox.Password="";CopyButton.IsEnabled=false;ClearWorlds();SetState("局域网联机","","未连接");});
                }
            });await Task.Yield();
        }
        catch(Exception ex){Notify(ex.Message);}
    }
    internal async Task StopAsync()
    {if(!running)return;stopping=true;StopButton.IsEnabled=HomeStop.IsEnabled=false;SetState("正在断开","释放当前会话与游戏连接","断开中");session?.RequestStop();if(run!=null)await run;}
    Task UiAsync(System.Action action)
    {
        if(closed)return Task.CompletedTask;if(DispatcherQueue.HasThreadAccess){action();return Task.CompletedTask;}
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!DispatcherQueue.TryEnqueue(()=>{try{if(!closed)action();completion.SetResult();}catch(Exception ex){completion.SetException(ex);}}))completion.TrySetResult();return completion.Task;
    }
    void OnLog(string message)=>_=UiAsync(()=>
    {
        if(logs.Text.Length>60000)logs.Text="";logs.Text+=$"{DateTime.Now:HH:mm:ss}  {message}{Environment.NewLine}";
        if(message.StartsWith("连接路径："))PathText.Text=message[5..].Split("，")[0].Split("；")[0];
        if(message.StartsWith("等待存档接入方")||message.StartsWith("分享信息已生成"))SetState("等待朋友接入","复制分享信息，私发给存档接入方。","等待配对");
        else if(message.StartsWith("PIN 验证成功")){
            if(ConnectionMode.SelectedIndex==2)PathText.Text="TCP 直连";
            connectedTime.Restart();SetState("已安全连接",joiner?"正在查找朋友开放的存档…":"请在游戏中选择“对局域网开放”。","已连接");
        }
    });
    void SetState(string title,string hint,string compact){if(!running)connectedTime.Reset();StateTitle.Text=title;StateHint.Text=hint;TopStatus.Text=compact;RefreshLiveStatus();}
    void OnWorld(WorldNotice notice)=>_=UiAsync(()=>
    {
        var old=worlds.FirstOrDefault(x=>x.Key==notice.Key);if(!notice.Available){if(old!=null)RemoveWorld(old);return;}if(old!=null){old.Seen=DateTime.UtcNow;return;}
        var world=new WorldItem(notice.Key,notice.Title,$"{notice.Host}:{notice.Port}");worlds.Add(world);var item=new Border{Padding=new(16),CornerRadius=new(12),Background=new SolidColorBrush(Color.FromArgb(24,104,146,182)),Child=Stack(Heading(world.Title,18),Number(world.Endpoint,16),Action(joiner?"复制备用地址":"复制存档地址",(_,_)=>Copy(world.Endpoint)))};rows[world.Key]=item;WorldRows.Children.Add(item);UpdateWorldCount();
    });
    void RemoveWorld(WorldItem world){worlds.Remove(world);if(rows.Remove(world.Key,out var element))WorldRows.Children.Remove(element);UpdateWorldCount();}
    void ClearWorlds(){worlds.Clear();rows.Clear();WorldRows.Children.Clear();UpdateWorldCount();}
    void UpdateWorldCount()
    {
        counter.Text=worlds.Count.ToString();counter.Visibility=worlds.Count>0?Visibility.Visible:Visibility.Collapsed;
        EmptyWorlds.Visibility=worlds.Count==0?Visibility.Visible:Visibility.Collapsed;
        WorldsButton.Visibility=worlds.Count>0&&running?Visibility.Visible:Visibility.Collapsed;if(connectedTime.IsRunning)StateHint.Text=worlds.Count>0?(joiner?"在多人游戏中选择带〈LanPin〉标记的世界。":"存档已开放，等待朋友加入。"):(joiner?"正在查找朋友开放的存档…":"请在游戏中选择“对局域网开放”。");
    }
    void CopyShare(){if(running&&joiner)Copy(ConnectionMode.SelectedIndex!=2?ShareBox.Text:$"IP: {AddressBox.Text}\n端口: {PortBox.Text}\nPIN: {PinBox.Text}");}
    void Copy(string text){try{var data=new DataPackage();data.SetText(text);Clipboard.SetContent(data);Notify("已复制，请私下发送给朋友。",false);}catch{Notify("剪贴板暂时不可用，请稍后重试。");}}
    internal void Notify(string message,bool error=true){if(closed)return;toast.Message=message;toast.Severity=error?InfoBarSeverity.Warning:InfoBarSeverity.Informational;toast.IsOpen=true;}
    void SetAppearanceControls()
    {ThemeChoice.SelectedIndex=appearance.Theme=="light"?1:appearance.Theme=="dark"?2:0;GlassToggle.IsOn=appearance.DesktopGlass;BlurSlider.Value=appearance.Blur;ShadeSlider.Value=appearance.Shade;BlendSlider.Value=appearance.WallpaperBlend;PanelSlider.Value=appearance.PanelOpacity;FitCheck.IsChecked=appearance.FitInside;MotionCheck.IsChecked=appearance.ReduceMotion;PaletteChoice.SelectedIndex=appearance.Palette=="Dusk"?1:appearance.Palette=="Slate"?2:0;}
    void ReadAppearance()
    {
        if(!ready)return;bool blurChanged=appearance.Blur!=BlurSlider.Value;
        appearance=appearance with{Theme=ThemeChoice.SelectedIndex==1?"light":ThemeChoice.SelectedIndex==2?"dark":"system",DesktopGlass=GlassToggle.IsOn,Blur=BlurSlider.Value,Shade=ShadeSlider.Value,WallpaperBlend=BlendSlider.Value,PanelOpacity=PanelSlider.Value,FitInside=FitCheck.IsChecked==true,ReduceMotion=MotionCheck.IsChecked==true,Palette=PaletteChoice.SelectedIndex==1?"Dusk":PaletteChoice.SelectedIndex==2?"Slate":"Forest"};
        ApplyAppearance();saveTimer.Stop();saveTimer.Start();if(blurChanged){blurTimer.Stop();blurTimer.Start();}
    }
    void SystemColorsChanged(UISettings sender,object args)
    {if(appearance.Theme=="system")DispatcherQueue.TryEnqueue(ApplyAppearance);}
    void ApplyAppearance()
    {
        if(applyingAppearance)return;applyingAppearance=true;
        try
        {
            var system=systemSettings.GetColorValue(UIColorType.Background);bool dark=appearance.Theme=="dark"||(appearance.Theme=="system"&&system.R+system.G+system.B<384);
            Root.RequestedTheme=dark?ElementTheme.Dark:ElementTheme.Light;
            bool glass=Frame.Apply(appearance.DesktopGlass,dark);var tint=appearance.Palette switch{"Dusk"=>dark?Color.FromArgb(255,40,34,31):Color.FromArgb(255,255,238,230),"Slate"=>dark?Color.FromArgb(255,30,35,42):Color.FromArgb(255,232,241,255),_=>dark?Color.FromArgb(255,20,33,51):Color.FromArgb(255,226,239,251)};
            baseLayer.Background=new SolidColorBrush(tint);baseLayer.Opacity=glass?0:1;
            double density=Math.Clamp(appearance.Shade/.45,0,1.7);veil.Background=new SolidColorBrush(tint);veil.Opacity=glass?Math.Clamp((dark?.36:.64)*density,0,.90):0;
            PaintBackground();UpdateValues();
            WallpaperImage.Opacity=appearance.DesktopGlass?appearance.WallpaperBlend:1;WallpaperImage.Stretch=appearance.FitInside?Stretch.Uniform:Stretch.UniformToFill;
            MaterialStatus.Text=Frame.Material switch{"host"=>"当前材质　桌面毛玻璃","acrylic"=>"当前材质　桌面亚克力",_=>"普通背景"};WallpaperName.Text=appearance.Wallpaper==null?"默认山景 · 支持拖入 PNG、JPG 或 BMP":"自定义图片已保存在本机";
            foreach(var card in surfaceCards){card.Background=new SolidColorBrush(dark?Color.FromArgb(222,33,48,66):Color.FromArgb(221,255,255,255));card.BorderBrush=new SolidColorBrush(dark?Color.FromArgb(35,255,255,255):Color.FromArgb(170,255,255,255));}
            paneBrush.TintColor=tint;paneBrush.FallbackColor=tint;paneBrush.TintOpacity=appearance.PanelOpacity;Drawer.PaneBackground=paneBrush;logOverlay.Background=new SolidColorBrush(tint);
            if(appearance.ReduceMotion){foreach(var button in motionButtons){var b=ElementCompositionPreview.GetElementVisual(button);b.StopAnimation("Opacity");b.StopAnimation("Scale");b.Opacity=1;b.Scale=Vector3.One;}var visual=ElementCompositionPreview.GetElementVisual(pages);visual.StopAnimation("Translation");visual.StopAnimation("Opacity");visual.Properties.InsertVector3("Translation",Vector3.Zero);visual.Opacity=1;}
        }
        finally{applyingAppearance=false;}
    }
    internal async Task ImportWallpaperAsync(string path)
    {
        try{var imported=await store.ImportAsync(path);photo=imported.Photo;appearance=appearance with{Wallpaper=imported.Path};await RefreshWallpaperAsync();ApplyAppearance();SaveAppearance();}
        catch(Exception ex){if(Preview)throw;Notify("无法使用这张图片："+ex.Message);}
    }
    internal void ResetWallpaper(){wallpaperGeneration++;photo=null;WallpaperImage.Source=null;appearance=appearance with{Wallpaper=null};ApplyAppearance();SaveAppearance();}
    internal async Task RefreshWallpaperAsync()
    {int generation=++wallpaperGeneration;var current=photo;if(current==null)return;try{var bitmap=await current.ToBitmapAsync(appearance.Blur);if(!closed&&generation==wallpaperGeneration)WallpaperImage.Source=bitmap;}catch(Exception ex){if(!closed)Notify("背景处理失败："+ex.Message);}}
    internal void SetPreviewAppearance(Appearance value)
    {bool wasReady=ready;ready=false;appearance=value.Validated();SetAppearanceControls();ready=wasReady;ApplyAppearance();SaveAppearance();}
    void SaveAppearance(){try{store.Save(appearance);}catch{Notify("外观设置暂时无法保存，请检查本机数据目录。");}}
}

