using BattleScribeSpec.NewRecruit;

namespace BattleScribeSpec.Tests.Regression;

/// <summary>
/// Guards what the recorder records: New Recruit's own page, without the ad and consent scripts it loads
/// from elsewhere.
/// </summary>
/// <remarks>
/// <para>
/// The nightly snapshot failed on 2026-12-21 and 22 with a chunk missing from the recording. The recorder
/// had stopped early: the consent script shows visitors from the United States, where CI's runners are, a
/// bar across the page, and it covered the button the recorder clicks next. The same recorder passed from
/// Europe, where the banner is another one, so no local run could show it.
/// </para>
/// <para>
/// Hence a stand-in page rather than the live site: a page of NR's address, a script of the consent host's
/// address that covers it, both served by the test. In the <c>FrozenNrUiRoster</c> collection, with its
/// launch options, for the reason <see cref="NrUiSetupFailureMessageRegressionTests"/> gives.
/// </para>
/// </remarks>
[Collection("FrozenNrUiRoster")]
[Trait("Category", "Conformance")]
[Trait("Engine", "FrozenNrUiRoster")]
public sealed class HarRecorderThirdPartyRegressionTests
{
    private const string PageUrl = "https://www.newrecruit.eu/app";
    private const string ConsentScriptUrl = "https://fundingchoicesmessages.google.com/i/1";

    private static (bool Headless, float? SlowMo) LaunchOptions => (
        Environment.GetEnvironmentVariable("NR_HEADLESS") != "false",
        float.TryParse(Environment.GetEnvironmentVariable("NR_SLOW_MO"), out var sm) ? sm : null);

    [Fact]
    public async Task ARecording_NeverMeetsTheConsentBanner()
    {
        // The stand-in does what the real one did, or the second half proves nothing.
        Assert.Equal(1, await CountBannersAsync(refuseThirdParties: false));

        Assert.Equal(0, await CountBannersAsync(refuseThirdParties: true));
    }

    private static async Task<int> CountBannersAsync(bool refuseThirdParties)
    {
        var (headless, slowMo) = LaunchOptions;
        var browser = await NrBrowserHost.GetAsync(headless, slowMo);
        await using var context = await browser.NewContextAsync();

        await context.RouteAsync(PageUrl, route => route.FulfillAsync(new()
        {
            ContentType = "text/html",
            Body = $"<body><script src='{ConsentScriptUrl}'></script></body>",
        }));
        await context.RouteAsync(ConsentScriptUrl, route => route.FulfillAsync(new()
        {
            ContentType = "text/javascript",
            Body = "document.body.insertAdjacentHTML('beforeend', '<div class=\"fc-ccpa-root\">Do Not Sell</div>');",
        }));

        if (refuseThirdParties)
        {
            // Last, because Playwright asks the newest route first: refusing has to win over the stand-in.
            await HarRecorder.RefuseThirdPartiesAsync(context);
        }

        var page = await context.NewPageAsync();
        await page.GotoAsync(PageUrl);
        return await page.Locator(".fc-ccpa-root").CountAsync();
    }
}
