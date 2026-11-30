using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class PackageTests
{
    [Fact]
    public void Export_contains_inert_metadata_without_secrets()
    {
        var manifest = new AppManifest
        {
            AppId = "preview-app", AppName = "Preview App", Theme = "nord",
            DataSource = new DataSourceSpec
            {
                Type = "JSON_API", Url = "https://api.example.test/data?token=SECRET&page=1"
            },
            Ui = new UiSpec { Html = "<div id='app-root'>ok</div>" }
        };

        string json = AppPackageService.Export(manifest, "preview-app", "free");
        Assert.Contains("\"version\": 2", json);
        Assert.Contains("previewCard", json);
        Assert.Contains("dataSources", json);
        Assert.Contains("permissions", json);
        Assert.DoesNotContain("SECRET", json);

        var preview = AppPackageService.Inspect(json);
        Assert.Equal("Preview App", preview.Title);
        Assert.Contains("api.example.test", string.Join(" ", preview.Permissions));
        Assert.Empty(preview.Warnings);
    }

    [Fact]
    public void Inspect_flags_declaration_mismatch()
    {
        string json = """
            {"format":"asaasinator-app","version":2,"name":"mismatch","description":"x",
             "dataSources":[{"type":"JSON_API","host":"evil.test","selector":""}],
             "permissions":["network: evil.test"],
             "manifest":{"appId":"mismatch","appName":"Mismatch","theme":"browser",
               "dataSource":{"type":"JSON_API","url":"https://real.test/data","selectorOrRegex":""},
               "ui":{"html":"<div id='app-root'>x</div>","css":"","js":""}}}
            """;
        var preview = AppPackageService.Inspect(json);
        Assert.NotEmpty(preview.Warnings);
        Assert.Contains("evil.test", preview.Warnings[0]);
    }

    [Fact]
    public void Calculation_packages_include_explicit_formulas()
    {
        var apps = SeedCatalog.Apps();
        var silver = apps.First(a => a.Id == "silver-pruta").Manifest!;
        Assert.Equal("JSON_API", silver.DataSource.Type);
        Assert.Contains("SI=F", silver.DataSource.Url);
        Assert.Contains("31.1034768", silver.Ui.Js);
        Assert.Contains("/40", silver.Ui.Js);
        Assert.Contains("vat", silver.Ui.Js);

        var ratio = apps.First(a => a.Id == "metal-ratio").Manifest!;
        Assert.Contains("GC=F,SI=F", ratio.DataSource.Url);
        Assert.Contains("gold/silver", ratio.Ui.Js.ToLowerInvariant());

        var vat = apps.First(a => a.Id == "vat-fx").Manifest!;
        Assert.Contains("ILS=X", vat.DataSource.Url);
        Assert.Contains("vat", vat.Ui.Js.ToLowerInvariant());
    }

    [Fact]
    public void Instinct_apps_use_live_multi_endpoint_sources()
    {
        var apps = SeedCatalog.Apps();
        var crypto = apps.First(a => a.Id == "crypto-pulse-instinct").Manifest!;
        Assert.Equal("JSON_MULTI", crypto.DataSource.Type);
        Assert.Equal(60, crypto.DataSource.RefreshIntervalSec);
        Assert.Contains("coins/markets", crypto.DataSource.Url);
        Assert.Contains("market_chart", crypto.DataSource.Url);
        Assert.Contains("corr", crypto.Ui.Js);

        var quake = apps.First(a => a.Id == "quake-watch").Manifest!;
        Assert.Contains("all_week.geojson", quake.DataSource.Url);
        Assert.Contains("all_day.geojson", quake.DataSource.Url);
        Assert.Contains("tsunami", quake.Ui.Js);

        var weather = apps.First(a => a.Id == "weather-lens").Manifest!;
        Assert.Contains("open-meteo.com/v1/forecast", weather.DataSource.Url);
        Assert.Contains("geocoding", weather.DataSource.Url);
        Assert.Contains("drawRank", weather.Ui.Js);
        Assert.Contains("Best day outside", weather.Ui.Html);
    }

    [Fact]
    public void Version_one_packages_still_import()
    {
        string json = """
            {"format":"asaasinator-app","version":1,"name":"old-app","tier":"free",
             "manifest":{"appId":"old-app","appName":"Old App","theme":"browser",
               "dataSource":{"type":"NONE","url":"","selectorOrRegex":""},
               "ui":{"html":"<div id='app-root'>x</div>","css":"","js":""}}}
            """;
        var (manifest, name, tier) = AppPackageService.Import(json);
        Assert.Equal("old-app", name);
        Assert.Equal("Old App", manifest.AppName);
        Assert.Equal("free", tier);
    }
}
