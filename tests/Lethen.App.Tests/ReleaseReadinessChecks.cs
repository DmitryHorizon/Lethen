using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;

internal static partial class Program
{
    private static async Task CheckReleaseReadiness(App app)
    {
        int count=0;void Check(bool ok,string label){if(!ok)throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
        string Release(string tag,bool draft=false,bool preview=false,bool zip=true)=>JsonSerializer.Serialize(new{tag_name=tag,draft,prerelease=preview,html_url="https://untrusted.invalid/ignored",body="# Changes\n- Test update",assets=zip?new[]{new{name=$"Lethen-{tag.TrimStart('v')}-portable-win-x64.zip"}}:[]});
        Version installed=ReleaseUpdates.InstalledVersion;
        Version newer=new(installed.Major,installed.Minor+1,0);
        string newerTag="v"+newer;
        using var valid=JsonDocument.Parse("["+Release(newerTag,preview:true)+","+Release("v0.19.0")+"]");
        var notice=ReleaseUpdates.ReadList(valid.RootElement,new Version(0,18,17))!;
        Check(notice.Version==newer&&notice.PageUrl=="https://github.com/DmitryHorizon/Lethen/releases/tag/"+newerTag,"Updater finds a published beta and constructs a trusted release-page link");
        Check(notice.Notes=="# Changes\n- Test update","Release parsing preserves Markdown for the notification");
        foreach(string item in new[]{Release("v0.20.0",draft:true),Release("v0.20.0",zip:false),Release("v0.16.0"),Release("v0.20.0.1"),Release("voice-runtime-1.13.8-asr1")})
        {using var json=JsonDocument.Parse(item);Check(ReleaseUpdates.Read(json.RootElement,new Version(0,18,17)) is null,"Draft, incomplete, older, malformed and voice-runtime releases do not trigger a notice");}
        using var handler=new ReleaseFixtureHandler(_=>new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(valid.RootElement.GetRawText(),Encoding.UTF8,"application/json")});using var client=new HttpClient(handler);
        var fetched=await ReleaseUpdates.FetchAsync(new Version(0,18,17),CancellationToken.None,client);
        Check(fetched?.Version==newer&&handler.Requests==1,"Bounded release request uses only GitHub metadata and accepts the expected response");
        using var largeHandler=new ReleaseFixtureHandler(_=>new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[1024*1024+1])});using var largeClient=new HttpClient(largeHandler);bool limited=false;try{await ReleaseUpdates.FetchAsync(new Version(0,18,17),CancellationToken.None,largeClient);}catch(InvalidDataException){limited=true;}Check(limited,"Oversized update responses are rejected");
        using var errorHandler=new ReleaseFixtureHandler(_=>new HttpResponseMessage(HttpStatusCode.Forbidden));using var errorClient=new HttpClient(errorHandler);bool failed=false;try{await ReleaseUpdates.FetchAsync(new Version(0,18,17),CancellationToken.None,errorClient);}catch(HttpRequestException){failed=true;}Check(failed,"GitHub failures are reported to the caller without installing anything");
        using var cancel=new CancellationTokenSource();cancel.Cancel();bool cancelled=false;try{await ReleaseUpdates.FetchAsync(new Version(0,18,17),cancel.Token,client);}catch(OperationCanceledException){cancelled=true;}Check(cancelled,"Closing or exiting can cancel an update request");
        await CheckReleaseRateLimit(app,notice,Check);
        CheckReleaseMarkdown(app,notice,Check);
        Check((new AppSettings{SkippedUpdateVersion="0.20.0"}).Normalize().SkippedUpdateVersion=="0.20.0"&&(new AppSettings{SkippedUpdateVersion="invalid"}).Normalize().SkippedUpdateVersion=="","Skipped-version preference normalizes safely with the existing settings schema");
        AccentIcons.SetUpdateAvailable(false);
        var plain=AccentIcons.TrayIcon;var windowIcon=AccentIcons.WindowIcon;
        app.ObserveUpdate(notice);
        var badged=AccentIcons.TrayIcon!;var pixels=new byte[32*32*4];badged.CopyPixels(pixels,128,0);int dot=(26*32+26)*4;
        Check(AccentIcons.UpdateAvailable&&pixels[dot+2]==255&&pixels[dot+1]==10&&pixels[dot]==61,"Available update adds the red bottom-right tray badge");
        Check(ReferenceEquals(windowIcon,AccentIcons.WindowIcon),"Update badge does not alter the application window icon");
        app.ObserveUpdate(notice);Check(ReferenceEquals(badged,AccentIcons.TrayIcon),"Unchanged update status reuses the cached icon");
        app.ObserveUpdate(null);Check(!AccentIcons.UpdateAvailable&&ReferenceEquals(plain,AccentIcons.TrayIcon),"No newer complete release restores the original tray icon");
        app.ObserveUpdate(notice);
        app.ShowLibrary();var library=app.Windows.OfType<LibraryWindow>().Single();library.Left=20000;library.Top=20000;library.Width=1080;library.Height=720;
        var quick=new QuickWindow(false){DataContext=library.DataContext,AllowClose=true,Left=20000,Top=20000,Width=380,Height=520,ShowActivated=false};quick.Show();
        try
        {
            foreach(int rows in new[]{1,30,1})
            {
                app.History.Clear(true);for(int i=0;i<rows;i++)app.History.Add(new((uint)i,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("Inset fixture "+i+"\0")}}));
                await Task.Delay(100);
                foreach(var window in new Window[]{quick,library})
                {
                    window.UpdateLayout();var list=(ListBox)window.FindName("HistoryList");list.ScrollIntoView(list.Items[0]);SmoothScrollBehavior.ScrollToStart(list);window.UpdateLayout();await Task.Delay(25);window.UpdateLayout();
                    var viewer=Visuals<ScrollViewer>(list).Single();var presenter=(ScrollContentPresenter)viewer.Template.FindName("PART_ScrollContentPresenter",viewer);
                    Check(viewer.ComputedVerticalScrollBarVisibility==(rows==1?Visibility.Collapsed:Visibility.Visible),"Fixture reaches the expected scrollbar state: "+window.GetType().Name+" / "+rows);
                    Check(presenter.Margin.Right==(rows==1?12:0),"Right inset balances a hidden scrollbar and preserves existing visible-scrollbar geometry: "+window.GetType().Name);
                    if(rows==1)
                    {
                        var item=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);var parent=(FrameworkElement)list.Parent;var bounds=item.TransformToAncestor(parent).TransformBounds(new Rect(item.RenderSize));
                        Check(Math.Abs(bounds.Left-(parent.ActualWidth-bounds.Right))<2,"Single-card outer margins are symmetrical: "+window.GetType().Name);
                    }
                }
            }
            var close=Visuals<Button>(quick).Single(b=>AutomationProperties.GetName(b)==app.Text["CloseWindow"]);var surface=(Border)close.Template.FindName("CaptionSurface",close);
            var buttons=Visuals<Button>((DependencyObject)close.Parent).ToArray();Check(buttons.Length==3&&buttons.All(b=>b.ActualWidth==28&&b.ActualHeight==28)&&surface.CornerRadius==new CornerRadius(11),"Quick title buttons share 28-DIP size and the close button has matching rounded geometry");
        }
        finally{quick.Close();}
        foreach(var choice in new[]{("Dark","ru"),("Light","en")})
        {
            app.Text.Apply(choice.Item2);
            ThemeService.Apply(app.Settings with{Theme=choice.Item1,Language=choice.Item2});
            int opened=0,skips=0;bool allowSkip=false;var window=new UpdateNoticeWindow(notice,app.Text,new Version(0,19,0),()=>opened++,()=>{skips++;return allowSkip;}){Left=20000,Top=20000,ShowActivated=false};nint before=GetForegroundWindow();window.Show();ThemeService.ApplyWindow(window);window.UpdateLayout();
            try
            {
                Check(GetForegroundWindow()==before&&!window.IsActive,"Automatic update notice preserves foreground focus: "+choice.Item1);
                Check(window.Width==480&&window.Height==470,"Update notice uses the approved compact dimensions");
                Check(AccentIcons.UpdateAvailable,"Changing the theme retains the pending update badge");
                var root=(FrameworkElement)window.Content;
                foreach(var button in Visuals<Button>(window))
                {var bounds=button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));Check(bounds.Left>=0&&bounds.Top>=0&&bounds.Right<=root.ActualWidth+.5&&bounds.Bottom<=root.ActualHeight+.5,"Update action is inside the window: "+button.Content);}
                Visuals<Button>(window).Single(b=>AutomationProperties.GetName(b)==app.Text["UpdateOpenRelease"]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(opened==1,"Release button invokes only the explicit open action");
                var skip=Visuals<Button>(window).Single(b=>AutomationProperties.GetName(b)==app.Text["UpdateSkip"]);skip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(skips==1&&window.IsVisible,"Failed skip-preference save keeps the update notice open");allowSkip=true;skip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(skips==2&&!window.IsVisible,"Successful skip action closes the update notice");
            }
            finally{window.Close();}
        }
        app.ShowUpdateNotice(notice,false);var later=app.Windows.OfType<UpdateNoticeWindow>().Single();
        Visuals<Button>(later).Single(b=>AutomationProperties.GetName(b)==app.Text["UpdateLater"]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(AccentIcons.UpdateAvailable,"Later closes the notice while retaining the tray badge");
        app.ShowUpdateNotice(notice,false);var actual=app.Windows.OfType<UpdateNoticeWindow>().Single();Visuals<Button>(actual).Single(b=>AutomationProperties.GetName(b)==app.Text["UpdateSkip"]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(app.Settings.SkippedUpdateVersion==notice.Version.ToString()&&new Lethen.Storage.PortableSettingsStore(app.PortableDirectory).Load().Settings.SkippedUpdateVersion==notice.Version.ToString(),"Skip version is persisted in the isolated portable settings");
        Check(!AccentIcons.UpdateAvailable,"Skipping a version removes its badge immediately");
        app.ObserveUpdate(notice);Check(!AccentIcons.UpdateAvailable,"Checking a skipped version does not restore its badge");
        app.ObserveUpdate(notice with{Version=new Version(newer.Major,newer.Minor+1,0)});Check(AccentIcons.UpdateAvailable,"A newer version restores the badge after an older version was skipped");
        app.ShowUpdateNotice(notice,false);var older=app.Windows.OfType<UpdateNoticeWindow>().Single();
        Visuals<Button>(older).Single(b=>AutomationProperties.GetName(b)==app.Text["UpdateSkip"]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(AccentIcons.UpdateAvailable,"Skipping an older open notice does not hide a newer available release badge");
        app.ObserveUpdate(null);
        Console.WriteLine($"RELEASE_READINESS_RESULT {count} checks passed; no real network, Clipboard or user history used");
    }

    private static async Task CheckReleaseRateLimit(App app,ReleaseNotice notice,Action<bool,string> check)
    {
        var clock=new ReleaseTestClock(new DateTimeOffset(2026,12,5,10,0,0,TimeSpan.Zero));
        DateTimeOffset reset=clock.GetUtcNow().AddMinutes(12);
        async Task<ReleaseRateLimitException?> ReadLimit(HttpStatusCode status,string? remaining=null,string? retry=null,string body="")
        {
            using var handler=new ReleaseFixtureHandler(_=>
            {
                var response=new HttpResponseMessage(status){Content=new StringContent(body)};
                if(remaining is not null)
                {
                    response.Headers.Add("x-ratelimit-remaining",remaining);
                    response.Headers.Add("x-ratelimit-reset",reset.ToUnixTimeSeconds().ToString());
                }
                if(retry is not null)response.Headers.Add("Retry-After",retry);
                return response;
            });
            using var client=new HttpClient(handler);
            try{await ReleaseUpdates.FetchAsync(new Version(0,18,17),CancellationToken.None,client,clock);}
            catch(ReleaseRateLimitException limit){return limit;}
            catch(HttpRequestException){return null;}
            throw new Exception("Expected a response error");
        }
        check((await ReadLimit(HttpStatusCode.Forbidden,remaining:"0"))?.RetryAt==reset,"A primary rate limit waits until GitHub's reset time");
        check((await ReadLimit(HttpStatusCode.TooManyRequests,retry:"120"))?.RetryAt==clock.GetUtcNow().AddMinutes(2),"A secondary limit uses Retry-After seconds");
        check((await ReadLimit(HttpStatusCode.Forbidden,remaining:"0",retry:"3600"))?.RetryAt==clock.GetUtcNow().AddHours(1),"Overlapping deadlines use the later retry time");
        var secondary=await ReadLimit(HttpStatusCode.Forbidden,body:"{\"message\":\"You have exceeded a secondary rate limit.\"}");
        check(secondary is {RetryAt:null}&&await ReadLimit(HttpStatusCode.Forbidden,body:"Resource not accessible")==null,
            "A secondary limit without headers is distinguished from an unrelated 403");

        int calls=0,results=0;
        var first=new TaskCompletionSource<ReleaseNotice?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator=new ReleaseCheck(_=>++calls switch
        {
            1=>first.Task,
            2=>Task.FromException<ReleaseNotice?>(new ReleaseRateLimitException(reset)),
            3 or 4 or 6=>Task.FromException<ReleaseNotice?>(new ReleaseRateLimitException(null)),
            _=>Task.FromResult<ReleaseNotice?>(null)
        },CancellationToken.None,clock,_=>results++);
        using var waiting=new CancellationTokenSource();
        var background=coordinator.CheckAsync(CancellationToken.None);
        var manual=coordinator.CheckAsync(waiting.Token);
        waiting.Cancel();
        first.SetResult(notice);
        try{await manual;}catch(OperationCanceledException){}
        check(manual.IsCanceled&&(await background).Release==notice&&calls==1&&results==1,"Closing Settings cancels its wait without canceling the shared request");
        var limited=await coordinator.CheckAsync(CancellationToken.None);
        for(int i=0;i<5;i++)await coordinator.CheckAsync(CancellationToken.None);
        check(limited.Release==notice&&limited.RetryAt==reset&&calls==2&&results==2,"Manual retries during the pause reuse the last confirmed release and deadline");
        clock.UtcNow=reset;
        var retry=await coordinator.CheckAsync(CancellationToken.None);
        check(calls==3&&retry.RetryAt==reset.AddMinutes(1),"The request resumes at the deadline and missing headers trigger a one-minute pause");
        clock.UtcNow=retry.RetryAt!.Value;
        retry=await coordinator.CheckAsync(CancellationToken.None);
        check(retry.RetryAt==clock.GetUtcNow().AddMinutes(2),"Repeated limits without timing headers increase the pause");
        clock.UtcNow=retry.RetryAt!.Value;
        check((await coordinator.CheckAsync(CancellationToken.None)) is {Release:null,RetryAt:null},"A successful check clears the old pause and supersedes the previous release");
        retry=await coordinator.CheckAsync(CancellationToken.None);
        check(retry.RetryAt==clock.GetUtcNow().AddMinutes(1),"A successful response resets the fallback delay");

        var settings=new SettingsWindow(app);
        try
        {
            settings.ShowUpdateCheckResult(limited);
            var status=(TextBlock)settings.FindName("UpdateStatus");
            var download=(Button)settings.FindName("DownloadUpdateButton");
            var releases=(Button)settings.FindName("OpenReleasesButton");
            check(status.Text.Contains(notice.Version.ToString())&&status.Text.Contains(reset.LocalDateTime.ToString("g"))&&
                download.Visibility==Visibility.Visible&&releases.Visibility==Visibility.Visible,
                "Settings keeps the known release and shows a retry time and manual release link");
            settings.ShowUpdateCheckResult(new(null,reset));
            check(download.Visibility==Visibility.Collapsed&&releases.Visibility==Visibility.Visible,
                "A first-time rate limit offers the manual page without inventing an update result");
            settings.ShowUpdateCheckResult(new(null));
            check(status.Text==app.Text["UpdateCurrent"]&&releases.Visibility==Visibility.Collapsed,"A confirmed current version clears the pause message");
        }
        finally{settings.Close();}
    }

    private static void CheckReleaseMarkdown(App app,ReleaseNotice notice,Action<bool,string> check)
    {
        Uri? opened=null;
        var markdown="""
            # Lethen 0.19.2 — исправление очистки истории

            Исправлена **очистка истории** после перезапуска.

            - Сохраните папки `Data` и `Modules`.
            - Сохраните *свои настройки* и `settings.json`.
              1. [Страница релизов](../)
              2. [Файл](file:///c:/settings.json)

            ![Изображение](https://example.invalid/pixel.png) [GitHub](https://github.com/DmitryHorizon/Lethen)
            """;
        var panel=ReleaseMarkdown.Create(markdown,new Uri(notice.PageUrl),uri=>opened=uri);
        var heading=(TextBlock)panel.Children[0];
        var paragraph=(TextBlock)panel.Children[1];
        check(heading.Inlines.OfType<Run>().FirstOrDefault()?.Text.StartsWith("Lethen 0.19.2")==true&&
            heading.FontSize<=16&&heading.FontWeight==FontWeights.SemiBold,
            "Release headings are rendered compactly without Markdown syntax");
        check(paragraph.Inlines.OfType<Bold>().Single().Inlines.OfType<Run>().Single().Text=="очистка истории",
            "Strong emphasis appears in the notes");
        var lists=panel.Children.OfType<Grid>().ToArray();
        var formatted=lists.Select(row=>(TextBlock)row.Children[1]).ToArray();
        check(lists.Length==4&&((TextBlock)lists[0].Children[0]).Text=="•"&&
            ((TextBlock)lists[2].Children[0]).Text=="1."&&lists[2].Margin.Left>lists[0].Margin.Left,
            "Ordered and unordered lists retain their markers and nesting");
        check(formatted[0].Inlines.OfType<Run>().Any(run=>run.Text=="Data"&&run.FontFamily.Source=="Consolas")&&
            formatted[1].Inlines.OfType<Italic>().Any(),"Inline code and italic emphasis use their own formatting");
        var relative=formatted[2].Inlines.OfType<Hyperlink>().Single();
        var web=((TextBlock)panel.Children[^1]).Inlines.OfType<Hyperlink>().Single();
        check(relative.NavigateUri.Scheme=="https"&&formatted[3].Inlines.OfType<Hyperlink>().Count()==0&&
            web.NavigateUri.Host=="github.com"&&opened is null,"Only clicked web links are actionable, and images do not load");
        web.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        check(opened==web.NavigateUri,"Clicking a Markdown link invokes the browser action");
        var window=new UpdateNoticeWindow(notice with{Notes=markdown},app.Text,new Version(0,19,0),()=>{},()=>true)
            {Left=20000,Top=20000,ShowActivated=false};
        window.Show();window.UpdateLayout();
        try
        {
            var scroll=Visuals<ScrollViewer>(window).Single();
            check(window.Width==480&&window.Height==470&&scroll.Content is StackPanel&&
                scroll.VerticalScrollBarVisibility==ScrollBarVisibility.Auto,"Formatted notes keep the existing compact, scrollable update window");
        }
        finally{window.Close();}
    }

    private sealed class ReleaseTestClock(DateTimeOffset now):TimeProvider
    {
        internal DateTimeOffset UtcNow {get;set;}=now;
        public override DateTimeOffset GetUtcNow()=>UtcNow;
    }
    private sealed class ReleaseFixtureHandler(Func<HttpRequestMessage,HttpResponseMessage> respond):HttpMessageHandler
    {
        public int Requests{get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();Requests++;
            if(request.RequestUri?.Host!="api.github.com"||request.RequestUri.AbsolutePath!="/repos/DmitryHorizon/Lethen/releases"||!request.Headers.UserAgent.Any())throw new Exception("Unexpected update request");
            return Task.FromResult(respond(request));
        }
    }
}
