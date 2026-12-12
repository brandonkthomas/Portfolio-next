using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Portfolio.Web.Configuration;
using Portfolio.Web.Endpoints;
using Portfolio.Web.Services;

namespace Portfolio.Web.Tests;

public sealed class VisitorCounterTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly IPAddress Visitor = IPAddress.Parse("203.0.113.7");

    private readonly WebApplicationFactory<Program> _factory;

    public VisitorCounterTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public void An_address_counts_once_per_window()
    {
        var time = new ManualTime();
        var counter = CreateCounter(time);

        Assert.True(counter.TryRecord(Visitor));
        time.Advance(TimeSpan.FromHours(2.9));
        Assert.False(counter.TryRecord(Visitor));
        Assert.True(counter.TryRecord(IPAddress.Parse("203.0.113.8")));
        time.Advance(TimeSpan.FromHours(0.2));
        Assert.True(counter.TryRecord(Visitor));

        Assert.Equal(3, counter.Count);
    }

    [Fact]
    public void Ipv6_addresses_in_one_slash_64_count_as_one_visitor()
    {
        var counter = CreateCounter(new ManualTime());

        Assert.True(counter.TryRecord(IPAddress.Parse("2001:db8:1:2::10")));
        Assert.False(counter.TryRecord(IPAddress.Parse("2001:db8:1:2:abcd::1")));
        Assert.True(counter.TryRecord(IPAddress.Parse("2001:db8:1:3::10")));
        Assert.False(counter.TryRecord(null));
    }

    [Fact]
    public async Task The_count_survives_a_save_and_reload()
    {
        var directory = Directory.CreateTempSubdirectory("portfolio-visitors-").FullName;
        try
        {
            var counter = CreateCounter(new ManualTime(), directory);
            counter.TryRecord(Visitor);
            counter.TryRecord(IPAddress.Parse("203.0.113.8"));
            await counter.SaveAsync();

            Assert.Equal(2, CreateCounter(new ManualTime(), directory).Count);
            Assert.False(File.Exists(Path.Combine(directory, "visitors.json.tmp")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task An_unreadable_state_file_is_kept_for_repair()
    {
        var directory = Directory.CreateTempSubdirectory("portfolio-visitors-").FullName;
        var path = Path.Combine(directory, "visitors.json");
        try
        {
            await File.WriteAllTextAsync(path, "not json");
            var counter = CreateCounter(new ManualTime(), directory);
            counter.TryRecord(Visitor);
            await counter.SaveAsync();

            Assert.Equal(1, counter.Count);
            Assert.Equal("not json", await File.ReadAllTextAsync(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("same-origin", "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Version/27.0 Safari/605.1.15", true)]
    [InlineData("cross-site", "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Version/27.0 Safari/605.1.15", false)]
    [InlineData(null, "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Version/27.0 Safari/605.1.15", false)]
    [InlineData("same-origin", "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", false)]
    [InlineData("same-origin", "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 HeadlessChrome/153.0 Safari/537.36", false)]
    [InlineData("same-origin", "", false)]
    public async Task The_beacon_counts_only_same_origin_browsers(string? fetchSite, string userAgent, bool counts)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var counter = factory.Services.GetRequiredService<VisitorCounter>();

        using var request = new HttpRequestMessage(HttpMethod.Post, VisitEndpoint.Path);
        if (fetchSite is not null)
        {
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", fetchSite);
        }
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(new CacheControlHeaderValue { NoStore = true }, response.Headers.CacheControl);
        Assert.Equal(counts ? 1 : 0, counter.Count);
    }

    [Fact]
    public async Task Pages_show_the_all_time_visitor_count()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        Assert.Contains("0 all-time visitors", await client.GetStringAsync("/"), StringComparison.Ordinal);

        using var request = new HttpRequestMessage(HttpMethod.Post, VisitEndpoint.Path);
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 Safari/605.1.15");
        (await client.SendAsync(request)).Dispose();

        Assert.Contains("1 all-time visitor<", await client.GetStringAsync("/projects"), StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> CreateFactory() => _factory.WithWebHostBuilder(builder =>
    {
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PhotoCatalog:ManifestPath"] = Path.Combine(AppContext.BaseDirectory, "Fixtures", "empty-photos.v1.json")
            }));
        // TestServer has no client address; give every request the same one
        builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new VisitorAddressFilter()));
    });

    private static VisitorCounter CreateCounter(TimeProvider time, string statePath = "") =>
        new(Options.Create(new VisitorOptions { StatePath = statePath }), time, NullLogger<VisitorCounter>.Instance);

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class VisitorAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = Visitor;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
