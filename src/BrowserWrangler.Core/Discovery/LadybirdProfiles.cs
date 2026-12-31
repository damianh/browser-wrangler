using System.Runtime.Versioning;
using BrowserWrangler.Core.Models;

namespace BrowserWrangler.Core.Discovery;

[SupportedOSPlatform("windows")]
public static class LadybirdProfiles
{
    public static void Discover(Browser browser)
    {
        if (!browser.IsAutoDiscovered || browser.Engine != BrowserEngine.Ladybird)
        {
            return;
        }

        BrowserDiscovery.AddDefaultProfileIfEmpty(browser);
        const string url = $"\"{BrowserProfile.UrlArgName}\"";

        if (Directory.Exists(browser.DataPath))
        {
            foreach (string name in Directory.EnumerateDirectories(browser.DataPath)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => name.Length > 0 && name != "default" && name.All(c =>
                    char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-'))
                .Order(StringComparer.Ordinal))
            {
                browser.Profiles.Add(new BrowserProfile(browser, $"profile-{name}", name, $"--profile={name} {url}")
                {
                    SortOrder = browser.Profiles.Count,
                });
            }
        }

        browser.Profiles.Add(new BrowserProfile(browser, "private", "Private", $"--new-window --private {url}")
        {
            IsIncognito = true,
            SortOrder = browser.Profiles.Count,
        });
    }
}
