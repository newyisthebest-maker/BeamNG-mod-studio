// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.Blueprint;

namespace BMS.Tests;

public class ReferenceBoostTests
{
    [Theory]
    [InlineData("bmw_m5_cs_2021.jpg", "BMW M5 CS 2021")]
    [InlineData("BMW M5 CS (2021).png", "BMW M5 CS 2021")]
    [InlineData("subaru-impreza-wrx-sti-2015.webp", "Subaru Impreza WRX STI 2015")]
    [InlineData("Alpina_B5_Bi_Turbo_2018.jpg", "Alpina B5 BI Turbo 2018")]
    [InlineData("Infiniti QX60 (2016).png", "Infiniti QX60 2016")]
    [InlineData("2021 BMW M5 CS blueprint.png", "2021 BMW M5 CS")]
    public void Filename_ParsesExactCarModelName(string filename, string expected)
    {
        Assert.Equal(expected, CarModelName.FromFilename(filename));
        Assert.False(CarModelName.IsGenericFilename(filename));
    }

    [Theory]
    [InlineData("image.png")]
    [InlineData("download.jpg")]
    [InlineData("blueprint.jpg")]
    [InlineData("IMG_1234.jpg")]
    [InlineData("photo.png")]
    public void Filename_IgnoresGenericCameraNames(string filename)
    {
        Assert.True(CarModelName.IsGenericFilename(filename));
        Assert.Null(CarModelName.FromFilename(filename));
    }

    [Fact]
    public void Caption_ReadsModelNameFromBlueprintBanner()
    {
        var caption = "BMW M5 CS (2021)\nFront  Side  Rear  Top\nScale 1:18";
        Assert.Equal("BMW M5 CS 2021", CarModelName.FromCaption(caption));
        Assert.Equal("Infiniti QX60 2016", CarModelName.FromCaption("INFINITI QX60 (2016)"));
    }

    [Fact]
    public void WikimediaQuery_TargetsCommonsFilesAndFiltersBadPhotos()
    {
        var url = WikimediaCarPhotos.BuildSearchUrl("BMW M5 CS 2021", "side");
        Assert.Contains("https://commons.wikimedia.org/w/api.php", url);
        Assert.Contains("action=query", url);
        Assert.Contains("generator=search", url);
        Assert.Contains("gsrnamespace=6", url);
        Assert.Contains("prop=imageinfo", url);
        Assert.Contains("iiprop=url|mime|size", url);
        Assert.Contains("format=json", url);
        Assert.Contains("BMW%20M5%20CS%202021", url);

        Assert.True(WikimediaCarPhotos.Accept("File:BMW M5 CS side.jpg", "image/jpeg", 1280, 720, "https://upload.wikimedia.org/side.jpg"));
        Assert.False(WikimediaCarPhotos.Accept("File:BMW M5 CS logo.svg", "image/svg+xml", 1280, 720, "https://upload.wikimedia.org/logo.svg"));
        Assert.False(WikimediaCarPhotos.Accept("File:BMW M5 CS interior.jpg", "image/jpeg", 1280, 720, "https://upload.wikimedia.org/interior.jpg"));
        Assert.False(WikimediaCarPhotos.Accept("File:BMW badge.png", "image/png", 800, 600, "https://upload.wikimedia.org/badge.png"));
        Assert.False(WikimediaCarPhotos.Accept("File:tiny.jpg", "image/jpeg", 320, 200, "https://upload.wikimedia.org/tiny.jpg"));
        Assert.False(WikimediaCarPhotos.Accept("File:portrait.jpg", "image/jpeg", 700, 1100, "https://upload.wikimedia.org/portrait.jpg"));

        const string json = """
        {"query":{"pages":{
          "1":{"title":"File:BMW M5 CS side profile.jpg","imageinfo":[{"mime":"image/jpeg","width":1600,"height":900,"thumbwidth":1280,"thumbheight":720,"thumburl":"https://upload.wikimedia.org/wikipedia/commons/thumb/side.jpg","url":"https://upload.wikimedia.org/wikipedia/commons/side.jpg"}]},
          "2":{"title":"File:BMW M5 CS interior.jpg","imageinfo":[{"mime":"image/jpeg","width":1600,"height":900,"url":"https://upload.wikimedia.org/wikipedia/commons/interior.jpg"}]},
          "3":{"title":"File:BMW roundel logo.svg","imageinfo":[{"mime":"image/svg+xml","width":512,"height":512,"url":"https://upload.wikimedia.org/wikipedia/commons/logo.svg"}]},
          "4":{"title":"File:small.jpg","imageinfo":[{"mime":"image/jpeg","width":400,"height":240,"url":"https://upload.wikimedia.org/wikipedia/commons/small.jpg"}]}
        }}}
        """;
        var picked = WikimediaCarPhotos.SelectCandidates(json, "side");
        Assert.Single(picked);
        Assert.Contains("side profile", picked[0].Title, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1280, picked[0].Width);
    }
}
