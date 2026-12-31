using BrowserWrangler.Core.Discovery;
using BrowserWrangler.Core.Launching;
using BrowserWrangler.Core.Models;
using Microsoft.Data.Sqlite;

namespace BrowserWrangler.Core.Tests;

public class DiscoveryParserTests
{
    [Fact]
    public void Ladybird_fingerprint_recognizes_the_installed_executable()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string exe = Path.Combine(temp.FullName, "LadyBird.exe");
            File.WriteAllText(exe, "");
            var browser = new Browser("ladybird", "Ladybird", exe);

            BrowserDiscovery.Fingerprint(exe, browser);

            Assert.Equal(BrowserEngine.Ladybird, browser.Engine);
            Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Ladybird", "Profiles"), browser.DataPath);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void Ladybird_discovery_routes_to_named_profiles_and_private_window()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory();
        try
        {
            foreach (string name in new[] { "work_2", "private", "default", "-personal", "MixedCase" })
            {
                root.CreateSubdirectory(name);
            }

            var browser = new Browser("ladybird", "Ladybird", "ladybird.exe")
            {
                Engine = BrowserEngine.Ladybird,
                IsAutoDiscovered = true,
                DataPath = root.FullName,
            };

            LadybirdProfiles.Discover(browser);
            BrowserMerger.Sort([browser]);

            var link = new ClickPayload("https://example.com/?a=1&b=2") { AppMode = true };
            Assert.Collection(browser.Profiles,
                p => Assert.Equal(("default", false, "\"https://example.com/?a=1&b=2\""),
                    (p.Id, p.IsIncognito, BrowserLauncher.BuildArguments(p, link))),
                p => Assert.Equal("--profile=-personal \"https://example.com/?a=1&b=2\"", BrowserLauncher.BuildArguments(p, link)),
                p => Assert.Equal(("profile-private", false, "--profile=private \"https://example.com/?a=1&b=2\""),
                    (p.Id, p.IsIncognito, BrowserLauncher.BuildArguments(p, link))),
                p => Assert.Equal("work_2", p.Name),
                p => Assert.Equal(("private", true, "--new-window --private \"https://example.com/?a=1&b=2\""),
                    (p.Id, p.IsIncognito, BrowserLauncher.BuildArguments(p, link))));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Ladybird_discovery_preserves_the_existing_default_before_first_launch()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            var saved = new Browser("ladybird", "Ladybird", "ladybird.exe") { IsAutoDiscovered = true };
            BrowserDiscovery.AddDefaultProfileIfEmpty(saved);
            BrowserProfile oldDefault = Assert.Single(saved.Profiles);
            oldDefault.IsHidden = true;
            oldDefault.UserArg = "--new-window";
            oldDefault.Rules.Add(new MatchRule());
            var fresh = new Browser(saved.Id, saved.Name, saved.OpenCommand)
            {
                Engine = BrowserEngine.Ladybird,
                IsAutoDiscovered = true,
                DataPath = Path.Combine(temp.FullName, "not-created"),
            };

            LadybirdProfiles.Discover(fresh);
            Browser browser = Assert.Single(BrowserMerger.Merge([fresh], [saved]));

            Assert.Collection(browser.Profiles,
                p =>
                {
                    Assert.Equal(oldDefault.LongId, p.LongId);
                    Assert.True(p.IsHidden);
                    Assert.Equal("--new-window", p.UserArg);
                    Assert.Same(oldDefault.Rules[0], Assert.Single(p.Rules));
                },
                p => Assert.True(p.IsIncognito));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void ParseLocalState_reads_profiles_from_info_cache()
    {
        const string json = """
        {
          "profile": {
            "info_cache": {
              "Default": { "name": "Personal", "gaia_picture_file_name": "pic.png" },
              "Profile 1": { "name": "Person 2", "shortcut_name": "Work" }
            }
          }
        }
        """;

        var profiles = ChromiumProfiles.ParseLocalState(json);

        Assert.Equal(2, profiles.Count);
        Assert.Equal(new ChromiumProfileInfo("Default", "Personal", "pic.png"), profiles[0]);
        // shortcut_name wins over name
        Assert.Equal(new ChromiumProfileInfo("Profile 1", "Work", null), profiles[1]);
    }

    [Fact]
    public void ParseLocalState_handles_missing_info_cache()
    {
        Assert.Empty(ChromiumProfiles.ParseLocalState("{}"));
        Assert.Empty(ChromiumProfiles.ParseLocalState("""{"profile":{}}"""));
    }

    [Fact]
    public void ParseProfilesIni_reads_classic_profiles_and_install_binding()
    {
        const string ini = """
        [Install308046B0AF4A39CB]
        Default=Profiles/abc.default-release
        Locked=1

        [Profile1]
        Name=default
        IsRelative=1
        Path=Profiles/xyz.default
        Default=1

        [Profile0]
        Name=default-release
        IsRelative=1
        Path=Profiles/abc.default-release

        [General]
        StartWithLastProfile=1
        Version=2
        """;

        var profiles = FirefoxProfiles.ParseProfilesIni(ini);

        Assert.Equal(2, profiles.Count);
        FirefoxProfileInfo bound = profiles.Single(p => p.SectionId == "Profile0");
        Assert.Equal("default-release", bound.Name);
        Assert.Equal("308046B0AF4A39CB", bound.InstallationId);
        FirefoxProfileInfo unbound = profiles.Single(p => p.SectionId == "Profile1");
        Assert.Equal(string.Empty, unbound.InstallationId);
        Assert.True(unbound.IsRelative);
    }

    [Fact]
    public void ParseProfilesIni_ignores_profile_groups_section()
    {
        const string ini = """
        [ProfileGroups]
        StoreIds=dedicated-profile

        [Profile0]
        Name=Work
        Path=Profiles/work.default-release
        """;

        FirefoxProfileInfo profile = Assert.Single(FirefoxProfiles.ParseProfilesIni(ini));
        Assert.Equal("Profile0", profile.SectionId);
    }

    [Fact]
    public void ParseProfilesIni_keeps_profiles_with_store_id()
    {
        const string ini = """
        [Profile0]
        Name=Work
        IsRelative=1
        Path=Profiles/work.default-release
        StoreID=dedicated-profile
        """;

        var profiles = FirefoxProfiles.ParseProfilesIni(ini);

        FirefoxProfileInfo profile = Assert.Single(profiles);
        Assert.Equal("Profile0", profile.SectionId);
        Assert.Equal("Work", profile.Name);
        Assert.Equal("Profiles/work.default-release", profile.Path);
        Assert.Equal("dedicated-profile", profile.StoreId);
    }

    [Fact]
    public void Discover_adds_profiles_with_store_id()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "profiles.ini"), """
            [Profile0]
            Name=Work
            IsRelative=1
            Path=Profiles/work.default-release
            StoreID=dedicated-profile
            """);

            var browser = new Browser("firefox", "Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe")
            {
                IsAutoDiscovered = true,
                Engine = BrowserEngine.Gecko,
                DataPath = dir,
            };

            FirefoxProfiles.Discover(browser);

            Assert.Collection(
                browser.Profiles,
                profile =>
                {
                    Assert.Equal("Profile0", profile.Id);
                    Assert.Equal("Work", profile.Name);
                    Assert.Equal(
                        $"\"%url%\" -foreground -profile \"{Path.Combine(dir, "Profiles", "work.default-release")}\"",
                        profile.LaunchArg);
                },
                profile =>
                {
                    Assert.Equal("private", profile.Id);
                    Assert.True(profile.IsIncognito);
                });
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Discover_reads_profile_groups_sqlite_for_modern_profiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

            try
            {
                File.WriteAllText(Path.Combine(dir, "profiles.ini"), """
                [Install308046B0AF4A39CB]
                Default=Profiles/znyagmvf.default-release
                Locked=1

                [Profile0]
                Name=default-release
                IsRelative=1
                Path=Profiles/znyagmvf.default-release
                StoreID=edddb5b7
                """);

                string groupsDir = Path.Combine(dir, "Profile Groups");
                Directory.CreateDirectory(groupsDir);
                string dbPath = Path.Combine(groupsDir, "edddb5b7.sqlite");
                SqliteProviderBootstrap.EnsureInitialized();
                using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = dbPath,
                    Pooling = false,
                }.ToString()))
                {
                    connection.Open();
                    using (SqliteCommand create = connection.CreateCommand())
                    {
                        create.CommandText = """
                        CREATE TABLE Profiles (
                          id INTEGER NOT NULL PRIMARY KEY,
                          path TEXT NOT NULL UNIQUE,
                          name TEXT NOT NULL,
                          avatar TEXT NOT NULL,
                          themeId TEXT NOT NULL,
                          themeFg TEXT NOT NULL,
                          themeBg TEXT NOT NULL
                        );
                        """;
                        create.ExecuteNonQuery();
    }

                    using (SqliteCommand insert = connection.CreateCommand())
                    {
                        insert.CommandText = """
                        INSERT INTO Profiles (id, path, name, avatar, themeId, themeFg, themeBg) VALUES
                        (1, 'Profiles\znyagmvf.default-release', 'Personal', 'craft', 'default-theme@mozilla.org', 'rgb(255,255,255)', 'rgb(28, 27, 34)'),
                        (2, 'Profiles\7KX43bSd.Profile 1', 'Duende', 'briefcase', '{8f6c981d-b7e7-4bd4-9146-ef6b2acf62b4}', 'rgb(255, 255, 255)', 'rgb(98, 57, 151)');
                        """;
                        insert.ExecuteNonQuery();
                    }
                }

                var browser = new Browser("firefox", "Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe")
                {
                    IsAutoDiscovered = true,
                    Engine = BrowserEngine.Gecko,
                    DataPath = dir,
                };

                FirefoxProfiles.Discover(browser, "308046B0AF4A39CB");

                Assert.Contains(browser.Profiles, p => p.Name == "Personal" && p.Id == "Profile0");
                string duendePath = Path.Combine(dir, "Profiles", "7KX43bSd.Profile 1");
                Assert.Contains(
                    browser.Profiles,
                    p => p.Name == "Duende" && p.LaunchArg == $"\"%url%\" -foreground -profile \"{duendePath}\"");
                string personalPath = Path.Combine(dir, "Profiles", "znyagmvf.default-release");
                Assert.Contains(
                    browser.Profiles,
                    p => p.Name == "Personal" && p.LaunchArg == $"\"%url%\" -foreground -profile \"{personalPath}\"");
                Assert.Contains(browser.Profiles, p => p.Id == "private" && p.IsIncognito);
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }

    [Fact]
    public void ParseContainersJson_reads_public_container_identities()
    {
        const string json = """
        {
          "identities": [
            { "public": true, "userContextId": 1, "l10nID": "userContextPersonal.label" },
            { "public": true, "userContextId": 2, "name": "Dev Team" },
            { "public": false, "userContextId": 3, "name": "Hidden" }
          ]
        }
        """;

        var containers = FirefoxProfiles.ParseContainersJson(json);

        Assert.Equal(2, containers.Count);
        Assert.Equal(new FirefoxContainerInfo("1", "Personal"), containers[0]);
        Assert.Equal(new FirefoxContainerInfo("2", "Dev Team"), containers[1]);
    }

    [Fact]
    public void Discover_adds_container_profiles_from_profile_containers_json()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "profiles.ini"), """
            [Profile0]
            Name=default-release
            IsRelative=1
            Path=Profiles/abc.default-release
            """);

            string profileDir = Path.Combine(dir, "Profiles", "abc.default-release");
            Directory.CreateDirectory(profileDir);
            File.WriteAllText(Path.Combine(profileDir, "containers.json"), """
            {
              "identities": [
                { "public": true, "userContextId": 7, "name": "Dev Team" }
              ]
            }
            """);

            var browser = new Browser("firefox", "Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe")
            {
                IsAutoDiscovered = true,
                Engine = BrowserEngine.Gecko,
                DataPath = dir,
            };

            FirefoxProfiles.Discover(browser);

            Assert.Contains(browser.Profiles, p => p.Id == "Profile0" && p.Name == "default-release");
            Assert.Contains(browser.Profiles, p =>
                p.Id == "Profile0+c_7" &&
                p.Name == "default-release :: Dev Team" &&
                p.LaunchArg ==
                    $"\"ext+container:name=Dev%20Team&url=%url_encoded%\" -foreground -profile \"{profileDir}\"");
            Assert.Contains(browser.Profiles, p => p.Id == "private" && p.IsIncognito);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Discover_ignores_locked_containers_json()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "profiles.ini"), """
            [Profile0]
            Name=default-release
            IsRelative=1
            Path=Profiles/abc.default-release
            """);

            string profileDir = Path.Combine(dir, "Profiles", "abc.default-release");
            Directory.CreateDirectory(profileDir);
            string containersPath = Path.Combine(profileDir, "containers.json");
            File.WriteAllText(containersPath, """
            {
              "identities": [
                { "public": true, "userContextId": 7, "name": "Dev Team" }
              ]
            }
            """);

            var browser = new Browser("firefox", "Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe")
            {
                IsAutoDiscovered = true,
                Engine = BrowserEngine.Gecko,
                DataPath = dir,
            };

            using var lockStream = new FileStream(containersPath, FileMode.Open, FileAccess.Read, FileShare.None);

            FirefoxProfiles.Discover(browser);

            Assert.Contains(browser.Profiles, p => p.Id == "Profile0" && p.Name == "default-release");
            Assert.DoesNotContain(browser.Profiles, p => p.Id.StartsWith("Profile0+c_", StringComparison.Ordinal));
            Assert.Contains(browser.Profiles, p => p.Id == "private" && p.IsIncognito);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void UnmangleOpenCommand_strips_quotes_and_args()
    {
        Assert.Equal(
            @"C:\Program Files\Firefox\firefox.exe",
            BrowserDiscovery.UnmangleOpenCommand("\"C:\\Program Files\\Firefox\\firefox.exe\" -osint -url \"%1\""));
        Assert.Equal(@"C:\chrome.exe", BrowserDiscovery.UnmangleOpenCommand(@"C:\chrome.exe"));
    }

    [Theory]
    [InlineData("Firefox-308046B0AF4A39CB", "308046B0AF4A39CB")]
    [InlineData("Waterfox-6F940AC27A98DD61", "6F940AC27A98DD61")]
    [InlineData("Microsoft Edge", "Microsoft Edge")]
    [InlineData("Some-Browser", "Some-Browser")]
    public void GetInstanceId_extracts_gecko_install_hash_from_any_vendor_prefix(string keyName, string expected) =>
        Assert.Equal(expected, BrowserDiscovery.GetInstanceId(keyName));

    [Fact]
    public void GetIdFromOpenCommand_is_stable_md5()
    {
        string id1 = BrowserDiscovery.GetIdFromOpenCommand(@"C:\chrome.exe");
        string id2 = BrowserDiscovery.GetIdFromOpenCommand(@"C:\chrome.exe");
        Assert.Equal(id1, id2);
        Assert.Equal(32, id1.Length);
    }

    [Fact]
    public void AddDefaultProfileIfEmpty_adds_single_default()
    {
        var b = new Browser("id", "Some Browser", @"C:\some.exe") { IsAutoDiscovered = true };
        BrowserDiscovery.AddDefaultProfileIfEmpty(b);
        Assert.Single(b.Profiles);
        Assert.Equal("default", b.Profiles[0].Id);
        Assert.Equal("\"%url%\"", b.Profiles[0].LaunchArg);
    }
}
