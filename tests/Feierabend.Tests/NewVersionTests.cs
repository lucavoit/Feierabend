using System.Net;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Feierabend.Core;
using OtterKit;
using OtterKit.Ui;
using static Feierabend.Tests.WindowTests;

namespace Feierabend.Tests;

/// <summary>That new versions find their places in the window. How they work is tested in otter-kit.</summary>
[Collection(nameof(GermanTests))] // the language is one for the whole app, and other tests set it back
public sealed class NewVersionTests
{
    private static readonly byte[] File = new byte[46 << 20];

    private sealed class GitHub : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = request.RequestUri!.Segments[^1] switch
            {
                "latest" => new StringContent("""{"tag_name":"v1.3.0","body":"<!-- news [{\"en\":\"Heli cheers when you finish a day or a week.\",\"de\":\"Heli jubelt, wenn du einen Tag oder eine Woche schaffst.\"},{\"en\":\"Export has connectors with fixed days.\",\"de\":\"Der Export hat Connectoren mit fixen Tagen.\"},{\"en\":\"New versions come to you.\",\"de\":\"Neue Versionen kommen zu dir.\"}] -->","assets":[{"name":"Feierabend-1.3.0-x64.msi","size":48234496}]}"""),
                "SHA256SUMS.txt" => new StringContent($"{Convert.ToHexString(SHA256.HashData(File))}  Feierabend-1.3.0-x64.msi\n"),
                _ => new ByteArrayContent(File),
            },
        });
    }

    /// <summary>Dispatch waits only for a task with a result.</summary>
    private static Task Do(Func<Task> test) => Session.Dispatch(async () =>
    {
        try { await test(); }
        finally { Texts.Use(Language.English); }
        return true;
    }, CancellationToken.None);

    private static Updates At(TestTracker t, string version) => new("a/b", new(version), t.Folder, new HttpClient(new GitHub()), package: PackageKind.Msi);

    private static string Words(Window w) => string.Join(" | ", w.GetVisualDescendants().OfType<TextBlock>().Where(l => l.IsEffectivelyVisible).Select(l => l.Text));

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
            Settle();
        }
        Assert.True(done());
    }

    [Theory]
    [InlineData(Language.English, "Version 1.3.0 is here", "Get it, 46 MB", "Your times stay where they are.", "")]
    [InlineData(Language.German, "Version 1.3.0 ist da", "Holen, 46 MB", "Deine Zeiten bleiben, wo sie sind.", "de-")]
    public Task The_line_opens_the_panel_and_Heli_leaves_his_meadow(Language language, string title, string get, string keeps, string shots) => Do(async () =>
    {
        using var t = new TestTracker();
        t.Store.SaveSetting("setup", "done");
        t.Tracker.SetPreferences(t.Tracker.Preferences with { Language = language, Theme = language == Language.German ? Theme.Dark : Theme.Light });
        t.At("09:40");
        t.Tracker.ClockIn();
        t.At("11:10");
        var updates = At(t, "1.2.0");
        var w = OpenWindow(t, updates);
        Shot(w, shots + "update-none");
        await updates.LookAsync();
        var line = w.GetVisualDescendants().OfType<UpdateLine>().Single();
        await Until(() => line.IsVisible);
        Shot(w, shots + "update-line");
        Assert.Equal(1, Find<HeliView>(w, "Heli").Opacity);
        w.ShowUpdate();
        await Until(() => Words(w).Contains(title));
        await Until(() => Words(w).Contains(get));
        Assert.Equal(0, Find<HeliView>(w, "Heli").Opacity);
        await Task.Delay(1300, TestContext.Current.CancellationToken); // his eyes are open then
        Shot(w, shots + "update-panel");

        Click(Find<Button>(w, "Get"));
        await Until(() => Words(w).Contains(keeps));
        Shot(w, shots + "update-ready");
        Click(Find<Button>(w, "NotNow"));
        await Until(() => Find<HeliView>(w, "Heli").Opacity == 1);
        w.Close();
    });

    [Fact]
    public Task Shows_what_is_new_once_but_not_in_the_first_start() => Do(async () =>
    {
        using var t = new TestTracker();
        t.Store.SaveSetting("setup", "done");
        t.Tracker.SetStart(new(new(2027, 1, 4), 390, 25));
        await At(t, "1.2.0").LookAsync();
        var updates = At(t, "1.3.0");
        var w = OpenWindow(t, updates);
        var view = w.GetVisualDescendants().OfType<WhatsNewView>().Single();
        Assert.Contains("Welcome to 1.3.0", Words(w));
        Shot(w, "update-whats-new");
        w.SetUp();
        Settle();
        Assert.False(view.IsVisible);
        w.Close();

        w = OpenWindow(t, updates);
        Click(Find<Button>(w, "Nice"));
        Settle();
        Assert.DoesNotContain("Welcome to 1.3.0", Words(w));
        w.Close();
        Assert.Null(At(t, "1.3.0").WhatsNew);
    });

    [Fact]
    public Task The_settings_can_switch_it_off() => Do(async () =>
    {
        using var t = new TestTracker();
        t.Store.SaveSetting("setup", "done");
        var updates = At(t, "1.2.0");
        var w = OpenWindow(t, updates);
        w.Go("Settings");
        Settle();
        Click(Find<Button>(w, "Section_App"));
        Settle();
        var part = Find<UpdateSetting>(w, "UpdateSetting");
        part.BringIntoView();
        Settle();
        Shot(w, "update-settings");
        Find<CheckBox>(w, "LookForVersions").IsChecked = false;
        Assert.False(updates.On);
        Find<Button>(w, "MadeByOtters").BringIntoView();
        WindowTests.Shot(w, "settings-made-by");
        Click(Find<Button>(w, "LookNow"));
        await Until(() => Words(w).Contains("Feierabend 1.2.0, 1.3.0 is here"));
        w.Close();
    });
}
