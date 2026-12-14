using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
#if NET48
using System.Runtime.Serialization.Json;
using System.Text;
#else
using System.Text.Json;
#endif
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Avrora.PC;
public partial class MainWindow : Window
{
    private const int MaxTabs = 40;
    private readonly string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Avrora-PC");
    private readonly List<Tab> tabs = new();
    private Tab? current;
    private Task<CoreWebView2Environment>? environment;
    private bool amoled, shield = true, closing;
    private int blocked;
    private bool eco = true;
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private string? lastSaved;
    private readonly Dictionary<Tab, TextBlock> tabLabels = new();
    private static readonly string[] AdHosts = { "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adnxs.com" };
    private sealed class Tab { public string Url = ""; public string Title = "Новая вкладка"; public WebView2? View; public Task? Init; public bool Closed; public bool Home = true; public int Revision; public int AppliedRevision = -1; public CoreWebView2MemoryUsageTargetLevel? MemoryTarget; }
    public sealed class SavedTab
    {
        public string Url { get; set; } = "";
        public string Title { get; set; } = "";
    }
    public sealed class Session
    {
        public List<SavedTab> Tabs { get; set; } = new List<SavedTab>();
        public int Selected { get; set; }
        public bool Amoled { get; set; }
        public bool Shield { get; set; } = true;
        public bool Eco { get; set; } = true;
    }
    private static Session? ReadSession(string text)
    {
#if NET48
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(text)))
            return (Session?)new DataContractJsonSerializer(typeof(Session)).ReadObject(stream);
#else
        return JsonSerializer.Deserialize<Session>(text);
#endif
    }
    private static string WriteSession(Session value)
    {
#if NET48
        using (var stream = new MemoryStream())
        {
            new DataContractJsonSerializer(typeof(Session)).WriteObject(stream, value);
            return Encoding.UTF8.GetString(stream.ToArray());
        }
#else
        return JsonSerializer.Serialize(value);
#endif
    }
    public MainWindow() { InitializeComponent(); saveTimer.Tick += (_,_) => { saveTimer.Stop(); SaveNow(); }; }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try {
            var s = ReadSession(File.ReadAllText(Path.Combine(data,"session.json")));
            if (s != null) { amoled=s.Amoled; shield=s.Shield; eco=s.Eco; foreach(var item in s.Tabs.Take(MaxTabs)) { var url=SafeUrl(item.Url)?item.Url:""; tabs.Add(new Tab{Url=url,Title=string.IsNullOrWhiteSpace(item.Title)?"Новая вкладка":item.Title,Home=url.Length==0}); } if(tabs.Count>0) current=tabs[Math.Min(Math.Max(s.Selected,0),tabs.Count-1)]; }
        } catch { /* Missing or corrupt session falls back to home. */ }
        ApplyTheme(); if(current==null){current=new Tab();tabs.Add(current);} await Select(current);
    }
    private static bool SafeUrl(string? s)=>Uri.TryCreate(s,UriKind.Absolute,out var u) && u.Scheme==Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host) && string.IsNullOrEmpty(u.UserInfo);
    private static string ToUrl(string text) { text=text.Trim(); if(SafeUrl(text))return text; if(!text.Contains(' ')&&!text.Contains("://")&&text.Contains('.')&&SafeUrl("https://"+text))return "https://"+text; return "https://www.google.com/search?q="+Uri.EscapeDataString(text); }
    private async Task Select(Tab tab) { if(tab.Closed||closing)return; current=tab; Refresh(); ApplyMemoryTargets(); Save(); if(!tab.Home) await Ensure(tab); if(current==tab&&!closing)Refresh(); }
    private void Refresh() { if(closing)return; foreach(var t in tabs)if(t.View!=null)t.View.Visibility=t==current&&!t.Home?Visibility.Visible:Visibility.Collapsed; Home.Visibility=current==null||current.Home?Visibility.Visible:Visibility.Collapsed; Address.Text=current?.Url??""; RenderTabs(); UpdateControls(); }
    private void UpdateControls() { var c=current?.View?.CoreWebView2; Back.IsEnabled=current?.Home==false&&c?.CanGoBack==true; Forward.IsEnabled=current?.Home==false&&c?.CanGoForward==true; Shield.Content=shield?"Щит: вкл":"Щит: выкл"; Eco.Content=eco?"Eco: вкл":"Eco: выкл"; Status.Text=$"Avrora PC 0.1.5 Alpha  ·  Вкладок: {tabs.Count}  ·  Активных движков: {tabs.Count(t=>t.View?.CoreWebView2!=null)}  ·  Блокировок: {blocked}"; }
    private void RenderTabs()
    {
        TabStrip.Children.Clear(); tabLabels.Clear();
        foreach(var tab in tabs)
        {
            var surface=new Border { CornerRadius=new CornerRadius(10), BorderThickness=new Thickness(1), Margin=new Thickness(2,2,2,2), Width=182 };
            surface.SetResourceReference(Border.BackgroundProperty,tab==current?"Panel":"Bg");
            surface.SetResourceReference(Border.BorderBrushProperty,tab==current?"Accent":"Line");
            var p=new DockPanel { LastChildFill=true };
            var label=new TextBlock { Text=tab.Title, TextTrimming=TextTrimming.CharacterEllipsis, MaxWidth=130 };
            label.SetResourceReference(TextBlock.ForegroundProperty,tab==current?"Fg":"Muted");
            var b=new Button { Content=label, ToolTip=tab.Title, Margin=new Thickness(1), Padding=new Thickness(7,4,3,4) };
            b.Style=(Style)FindResource("QuietButton");
            b.Click+=async(_,_)=>await Select(tab);
            var x=new Button { Content="×", Width=27, Margin=new Thickness(1), Padding=new Thickness(2), ToolTip="Закрыть вкладку" };
            x.Style=(Style)FindResource("QuietButton");
            x.Click+=async(_,_)=>await Close(tab);
            DockPanel.SetDock(x,Dock.Right); p.Children.Add(x); p.Children.Add(b);
            surface.Child=p;tabLabels[tab]=label;TabStrip.Children.Add(surface);
        }
    }
    private void OnTabWheel(object sender, MouseWheelEventArgs e)
    {
        if(sender is ScrollViewer scroll && scroll.ScrollableWidth>0) { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-e.Delta);e.Handled=true; }
    }
    private void OnWindowStateChanged(object? sender,EventArgs e)
    {
        if(MaximizeButton==null)return;
        MaximizeButton.Content=WindowState==WindowState.Maximized?"❐":"□";
        MaximizeButton.ToolTip=WindowState==WindowState.Maximized?"Восстановить":"Развернуть";
    }
    private void OnMinimize(object sender,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
    private void OnMaximize(object sender,RoutedEventArgs e)
    {
        if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);
    }
    private void OnCloseWindow(object sender,RoutedEventArgs e)=>SystemCommands.CloseWindow(this);
    private async void OnHomeSearchKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter){e.Handled=true;await SubmitHomeSearch();}
    }
    private async void OnHomeSearchGo(object sender,RoutedEventArgs e)=>await SubmitHomeSearch();
    private async Task SubmitHomeSearch()
    {
        var query=HomeSearch.Text;
        if(string.IsNullOrWhiteSpace(query)){HomeSearch.Focus();return;}
        HomeSearch.Clear(); await Navigate(query);
    }
    private void ApplyMemoryTargets()
    {
        if(closing)return;
        foreach(var t in tabs)
        {
            if(t.Closed || t.View?.CoreWebView2 is not { } core)continue;
            var target=eco && t!=current ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
            if(t.MemoryTarget==target)continue;
            try { core.MemoryUsageTargetLevel=target; t.MemoryTarget=target; }
            catch(System.Runtime.InteropServices.COMException) { /* Older runtime: keep normal behavior. */ }
            catch(InvalidOperationException) { }
            catch(NotImplementedException) { }
        }
    }
    private Task Ensure(Tab tab) { if(tab.Closed||closing)return Task.CompletedTask; if(tab.Init?.IsCompleted==true && tab.View?.CoreWebView2==null)tab.Init=null; return tab.Init??=Init(tab); }
    private async Task Init(Tab tab) { WebView2? view=null; try {
        Directory.CreateDirectory(data); environment??=CoreWebView2Environment.CreateAsync(userDataFolder:Path.Combine(data,"Profile")); var env=await environment;
        if(tab.Closed||closing)return; view=new WebView2{Visibility=Visibility.Collapsed};tab.View=view;Pages.Children.Add(view); await view.EnsureCoreWebView2Async(env); if(tab.Closed||closing)return;
        var core=view.CoreWebView2; tab.MemoryTarget=null; ApplyMemoryTargets(); core.Settings.AreHostObjectsAllowed=false;core.Settings.IsWebMessageEnabled=false;core.Settings.AreDevToolsEnabled=false;
        core.NavigationStarting+=(_,e)=>{if(!SafeUrl(e.Uri))e.Cancel=true;};
        core.NewWindowRequested+=(_,e)=>{e.Handled=true;};
        core.SourceChanged+=(_,_)=>{if(tab.Closed||tab.Home||closing)return; if(SafeUrl(core.Source))tab.Url=core.Source;if(tab==current&&!Address.IsKeyboardFocusWithin)Address.Text=tab.Url; Save();};
        core.DocumentTitleChanged+=(_,_)=>{if(tab.Closed||tab.Home||closing)return;var title=string.IsNullOrWhiteSpace(core.DocumentTitle)?tab.Url:core.DocumentTitle;if(tab.Title==title)return;tab.Title=title;if(tabLabels.TryGetValue(tab,out var label)){label.Text=title;label.ToolTip=title;if(label.Parent is Button button)button.ToolTip=title;}Save();};
        core.HistoryChanged+=(_,_)=>{if(tab==current&&!closing)UpdateControls();};
        core.NavigationCompleted+=(_,e)=>{if(tab==current&&!closing){UpdateControls();if(!e.IsSuccess)Status.Text="Ошибка загрузки: "+e.WebErrorStatus;}};
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=(_,e)=>{if(!shield||e.ResourceContext==CoreWebView2WebResourceContext.Document||!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var u))return; if(AdHosts.Any(h=>u.Host.Equals(h,StringComparison.OrdinalIgnoreCase)||u.Host.EndsWith("."+h,StringComparison.OrdinalIgnoreCase))){e.Response=env.CreateWebResourceResponse(new MemoryStream(),403,"Blocked","Content-Type: text/plain");blocked++;}};
        if(!tab.Home&&SafeUrl(tab.Url)){tab.AppliedRevision=tab.Revision;core.Navigate(tab.Url);} if(tab==current)Refresh();
    } catch(Exception ex) { App.Log("WebView2 error: " + ex.GetType().FullName + " HRESULT=" + ex.HResult); if(view!=null){Pages.Children.Remove(view);view.Dispose();}tab.View=null;tab.MemoryTarget=null;if(environment?.IsFaulted==true)environment=null; if(!closing&&!tab.Closed){Status.Text="WebView2: "+ex.Message;MessageBox.Show("Не удалось запустить WebView2. Проверьте установку Microsoft Edge WebView2 Runtime.\n"+ex.Message,"Avrora PC");} } }
    private async Task Navigate(string text) { if(current==null||string.IsNullOrWhiteSpace(text))return;var t=current;int revision=++t.Revision; var url=ToUrl(text); t.Home=false;t.Url=url;Refresh();Save();await Ensure(t);if(!t.Closed&&!closing&&revision==t.Revision&&!t.Home&&t.AppliedRevision!=revision&&t.View?.CoreWebView2 is {} core){t.AppliedRevision=revision;core.Navigate(url);} }
    private async Task NewTab() { if(tabs.Count>=MaxTabs)return; var t=new Tab();tabs.Add(t);await Select(t);Address.Focus(); }
    private async Task Close(Tab t) { if(!tabs.Contains(t))return;int i=tabs.IndexOf(t);t.Closed=true;tabs.Remove(t);if(t.View!=null){Pages.Children.Remove(t.View);t.View.Dispose();}if(current==t){if(tabs.Count==0)tabs.Add(new Tab());await Select(tabs[Math.Min(i,tabs.Count-1)]);}else{Refresh();Save();} }
    private void Save() { if(closing||current==null)return; if(!saveTimer.IsEnabled)saveTimer.Start(); }
    private void SaveNow() { if(closing||current==null)return;try {Directory.CreateDirectory(data);var s=new Session { Tabs=tabs.Select(t=>new SavedTab { Url=t.Home?"":t.Url,Title=t.Title }).ToList(),Selected=tabs.IndexOf(current),Amoled=amoled,Shield=shield,Eco=eco };var serialized=WriteSession(s);if(serialized==lastSaved)return;var f=Path.Combine(data,"session.json");File.WriteAllText(f+".tmp",serialized);if(File.Exists(f))File.Replace(f+".tmp",f,null);else File.Move(f+".tmp",f);lastSaved=serialized;}catch(IOException){}catch(UnauthorizedAccessException){} }
    private void ApplyTheme() { void Set(string key,string hex)=>Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));Set("Bg",amoled?"#000000":"#0E131B");Set("Panel",amoled?"#080D0F":"#14212B");Set("Line",amoled?"#182326":"#293C48");Set("Fg",amoled?"#E4EDEF":"#FFFFFF");Set("Accent",amoled?"#50C8C7":"#55D6D5");Set("Hover",amoled?"#142023":"#20313C");Theme.Content=amoled?"Dark":"AMOLED";UpdateControls(); }
    private async void OnNew(object s,RoutedEventArgs e)=>await NewTab();
    private void OnBack(object s,RoutedEventArgs e){if(current?.View?.CanGoBack==true)current.View.GoBack();}
    private void OnForward(object s,RoutedEventArgs e){if(current?.View?.CanGoForward==true)current.View.GoForward();}
    private void OnReload(object s,RoutedEventArgs e){if(current?.Home==false)current.View?.Reload();}
    private void OnHome(object s,RoutedEventArgs e){if(current==null)return;current.Revision++;current.Home=true;current.Url="";current.Title="Новая вкладка";current.View?.CoreWebView2?.Stop();Refresh();Save();}
    private async void OnGo(object s,RoutedEventArgs e)=>await Navigate(Address.Text);
    private async void OnAddressKey(object s,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;await Navigate(Address.Text);}}
    private void OnFocusAddress(object s,RoutedEventArgs e){Address.Focus();Address.SelectAll();}
    private void OnShield(object s,RoutedEventArgs e){shield=!shield;UpdateControls();Save();}
    private void OnEco(object s,RoutedEventArgs e){eco=!eco;ApplyMemoryTargets();UpdateControls();Save();}
    private void OnTheme(object s,RoutedEventArgs e){amoled=!amoled;ApplyTheme();Save();}
    private async void OnShortcut(object s,KeyEventArgs e){if(Keyboard.Modifiers!=ModifierKeys.Control)return;switch(e.Key){case Key.L:e.Handled=true;Address.Focus();Address.SelectAll();break;case Key.T:e.Handled=true;await NewTab();break;case Key.W:e.Handled=true;if(current!=null)await Close(current);break;case Key.R:e.Handled=true;OnReload(s,e);break;}}
    private void OnClosing(object? s,System.ComponentModel.CancelEventArgs e){saveTimer.Stop();SaveNow();closing=true;foreach(var t in tabs){t.Closed=true;t.View?.Dispose();}}
}
