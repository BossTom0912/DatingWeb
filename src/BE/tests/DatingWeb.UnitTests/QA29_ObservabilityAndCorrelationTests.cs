using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using DatingWeb.Api.Middleware;
using DatingWeb.Application.Common;
using DatingWeb.Infrastructure.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace DatingWeb.UnitTests;

public class QA29_ObservabilityAndCorrelationTests
{
    private sealed class CapturingLogEventSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent)
        {
            Events.Enqueue(logEvent);
        }

        public string FormatAllAsCompactJson()
        {
            var formatter = new CompactJsonFormatter();
            var sb = new StringBuilder();
            using var writer = new StringWriter(sb);
            foreach (var logEvent in Events)
            {
                formatter.Format(logEvent, writer);
            }
            return sb.ToString();
        }
    }

    private static Logger CreateTestLogger(CapturingLogEventSink sink)
    {
        return new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Enrich.FromLogContext()
            .WriteTo.Sink(sink)
            .CreateLogger();
    }

    private static string? GetScalarProperty(LogEvent logEvent, string name)
    {
        if (logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue scalar)
        {
            return scalar.Value?.ToString();
        }
        return null;
    }

    private sealed class TestResponseFeature : Microsoft.AspNetCore.Http.Features.IHttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _onStarting = [];

        public int StatusCode { get; set; } = StatusCodes.Status200OK;
        public string? ReasonPhrase { get; set; }
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public Stream Body { get; set; } = new MemoryStream();
        public bool HasStarted { get; private set; }

        public void OnStarting(Func<object, Task> callback, object state)
        {
            _onStarting.Add((callback, state));
        }

        public void OnCompleted(Func<object, Task> callback, object state)
        {
        }

        public async Task FireOnStartingAsync()
        {
            for (var i = _onStarting.Count - 1; i >= 0; i--)
            {
                var (callback, state) = _onStarting[i];
                await callback(state);
            }
            HasStarted = true;
        }
    }

    private static DefaultHttpContext CreateHttpContextWithResponseFeature(out TestResponseFeature responseFeature)
    {
        var context = new DefaultHttpContext();
        responseFeature = new TestResponseFeature();
        context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(responseFeature);
        return context;
    }

    [Fact]
    public void CorrelationIdConstants_MatchSingleSourceContract()
    {
        Assert.Equal("DatingWeb.Audit.CorrelationId", CorrelationIdConstants.HttpContextItemKey);
        Assert.Equal("X-Correlation-Id", CorrelationIdConstants.HeaderName);
        Assert.Equal("CorrelationId", CorrelationIdConstants.LogPropertyName);
        Assert.Equal(64, CorrelationIdConstants.MaxHeaderLength);
    }

    [Theory]
    [InlineData("D")]
    [InlineData("N")]
    [InlineData("B")]
    [InlineData("P")]
    public void TryParseValid_ValidGuidFormats_Succeeds(string format)
    {
        var expected = Guid.NewGuid();
        var ok = CorrelationIdConstants.TryParseValid(expected.ToString(format), out var actual);

        Assert.True(ok);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryParseValid_RejectsEmptyNullWhitespaceCrlfOversizedAndNonGuid()
    {
        var validGuid = Guid.NewGuid().ToString("D");
        var invalidValues = new[]
        {
            null,
            string.Empty,
            "   ",
            Guid.Empty.ToString("D"),
            "not-a-guid",
            "abc\r\ninjected",
            $"{validGuid}\r\nX-Injected: evil",
            $"{validGuid}\n",
            $"{validGuid}\r",
            new string('a', 65),
            new string('x', 2000),
            new string('z', 5000)
        };

        foreach (var raw in invalidValues)
        {
            var ok = CorrelationIdConstants.TryParseValid(raw, out var parsed);
            Assert.False(ok, $"Expected invalid correlation id to be rejected: length={raw?.Length ?? 0}");
            Assert.Equal(Guid.Empty, parsed);
        }
    }

    [Fact]
    public async Task CorrelationIdMiddleware_ValidGuid_SyncsItemHeaderAndSerilogLogContext()
    {
        var sink = new CapturingLogEventSink();
        using var logger = CreateTestLogger(sink);
        var expected = Guid.NewGuid();
        var context = CreateHttpContextWithResponseFeature(out var responseFeature);
        context.Request.Headers[CorrelationIdConstants.HeaderName] = expected.ToString("N");

        var middleware = new CorrelationIdMiddleware(_ =>
        {
            logger.Information("Inside middleware pipeline");
            return responseFeature.FireOnStartingAsync();
        });

        await middleware.InvokeAsync(context);

        Assert.Equal(expected, context.Items[CorrelationIdConstants.HttpContextItemKey]);
        Assert.Equal(expected.ToString("D"), context.Response.Headers[CorrelationIdConstants.HeaderName].ToString());
        var logEvent = Assert.Single(sink.Events);
        Assert.Equal(expected.ToString("D"), GetScalarProperty(logEvent, "CorrelationId"));
    }

    [Fact]
    public async Task CorrelationIdMiddleware_MissingHeader_GeneratesValidGuidAndSyncsAll()
    {
        var sink = new CapturingLogEventSink();
        using var logger = CreateTestLogger(sink);
        var context = CreateHttpContextWithResponseFeature(out var responseFeature);

        var middleware = new CorrelationIdMiddleware(_ =>
        {
            logger.Information("Request without header");
            return responseFeature.FireOnStartingAsync();
        });

        await middleware.InvokeAsync(context);

        var itemGuid = Assert.IsType<Guid>(context.Items[CorrelationIdConstants.HttpContextItemKey]);
        Assert.NotEqual(Guid.Empty, itemGuid);
        Assert.Equal(itemGuid.ToString("D"), context.Response.Headers[CorrelationIdConstants.HeaderName].ToString());
        var logEvent = Assert.Single(sink.Events);
        Assert.Equal(itemGuid.ToString("D"), GetScalarProperty(logEvent, "CorrelationId"));
    }

    [Fact]
    public async Task CorrelationIdMiddleware_CrlfInjectionAndOversizedGarbage_RejectedAndReplaced()
    {
        var validGuid = Guid.NewGuid().ToString("D");
        var maliciousInputs = new[]
        {
            "abc\r\ninjected",
            $"{validGuid}\r\nSet-Cookie: evil=1",
            new string('A', 2000),
            new string('B', 5000),
            Guid.Empty.ToString("D"),
            "invalid-correlation-id"
        };

        foreach (var malicious in maliciousInputs)
        {
            var sink = new CapturingLogEventSink();
            using var logger = CreateTestLogger(sink);
            var context = CreateHttpContextWithResponseFeature(out var responseFeature);
            context.Request.Headers[CorrelationIdConstants.HeaderName] = malicious;

            var middleware = new CorrelationIdMiddleware(_ =>
            {
                logger.Information("Handled request");
                return responseFeature.FireOnStartingAsync();
            });

            await middleware.InvokeAsync(context);

            var itemGuid = Assert.IsType<Guid>(context.Items[CorrelationIdConstants.HttpContextItemKey]);
            Assert.NotEqual(Guid.Empty, itemGuid);

            var responseHeader = context.Response.Headers[CorrelationIdConstants.HeaderName].ToString();
            Assert.Equal(itemGuid.ToString("D"), responseHeader);
            Assert.DoesNotContain("\r", responseHeader, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", responseHeader, StringComparison.Ordinal);
            Assert.NotEqual(malicious, responseHeader);

            var logEvent = Assert.Single(sink.Events);
            var loggedCorrelationId = GetScalarProperty(logEvent, "CorrelationId");
            Assert.Equal(itemGuid.ToString("D"), loggedCorrelationId);

            var compactJson = sink.FormatAllAsCompactJson();
            Assert.DoesNotContain(malicious, compactJson, StringComparison.Ordinal);
            Assert.DoesNotContain("injected", compactJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Set-Cookie", compactJson, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CorrelationIdMiddleware_MultipleHeaders_RejectedAndReplaced()
    {
        var sink = new CapturingLogEventSink();
        using var logger = CreateTestLogger(sink);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var context = CreateHttpContextWithResponseFeature(out var responseFeature);
        context.Request.Headers[CorrelationIdConstants.HeaderName] =
            new Microsoft.Extensions.Primitives.StringValues([first.ToString("D"), second.ToString("D")]);

        var middleware = new CorrelationIdMiddleware(_ =>
        {
            logger.Information("Multi-header request");
            return responseFeature.FireOnStartingAsync();
        });

        await middleware.InvokeAsync(context);

        var generated = Assert.IsType<Guid>(context.Items[CorrelationIdConstants.HttpContextItemKey]);
        Assert.NotEqual(Guid.Empty, generated);
        Assert.NotEqual(first, generated);
        Assert.NotEqual(second, generated);
        Assert.Equal(generated.ToString("D"), context.Response.Headers[CorrelationIdConstants.HeaderName].ToString());
        Assert.Equal(generated.ToString("D"), GetScalarProperty(Assert.Single(sink.Events), "CorrelationId"));
    }

    [Fact]
    public async Task CorrelationIdMiddleware_OnStarting_RestoresHeaderIfOverwrittenOrClearedBeforeStart()
    {
        var expected = Guid.NewGuid();
        var context = CreateHttpContextWithResponseFeature(out var responseFeature);
        context.Request.Headers[CorrelationIdConstants.HeaderName] = expected.ToString("D");

        var middleware = new CorrelationIdMiddleware(async ctx =>
        {
            ctx.Response.Headers.Clear();
            ctx.Response.Headers[CorrelationIdConstants.HeaderName] = "tampered-value";
            await responseFeature.FireOnStartingAsync();
        });

        await middleware.InvokeAsync(context);

        Assert.Equal(expected.ToString("D"), context.Response.Headers[CorrelationIdConstants.HeaderName].ToString());
    }

    [Fact]
    public void AuditWriter_UsesSharedCorrelationIdItem_AndRejectsMaliciousHeaders()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(AuditWriter_UsesSharedCorrelationIdItem_AndRejectsMaliciousHeaders));
        var clock = new FakeTimeProvider();
        var accessor = new HttpContextAccessor();
        var writer = new AuditWriter(dbContext, clock, accessor);

        // Case 1: Reuses CorrelationId stored in HttpContext.Items by middleware
        var itemGuid = Guid.NewGuid();
        var ctx1 = new DefaultHttpContext();
        ctx1.Items[CorrelationIdConstants.HttpContextItemKey] = itemGuid;
        ctx1.Request.Headers[CorrelationIdConstants.HeaderName] = Guid.NewGuid().ToString("D");
        accessor.HttpContext = ctx1;

        writer.Stage(Guid.NewGuid(), "Test.FromItem", "User", Guid.NewGuid());
        Assert.Equal(itemGuid, dbContext.AuditLogs.Local.Last().CorrelationId);

        // Case 2: Rejects CRLF/empty/multi header when middleware item is absent
        var ctx2 = new DefaultHttpContext();
        ctx2.Request.Headers[CorrelationIdConstants.HeaderName] = "abc\r\ninjected";
        ctx2.TraceIdentifier = "not-a-guid";
        accessor.HttpContext = ctx2;

        writer.Stage(Guid.NewGuid(), "Test.InvalidHeader", "User", Guid.NewGuid());
        var generated = dbContext.AuditLogs.Local.Last().CorrelationId;
        Assert.True(generated.HasValue && generated.Value != Guid.Empty);
        Assert.Equal(generated.Value, ctx2.Items[CorrelationIdConstants.HttpContextItemKey]);

        // Case 3: Rejects Guid.Empty header
        var ctx3 = new DefaultHttpContext();
        ctx3.Request.Headers[CorrelationIdConstants.HeaderName] = Guid.Empty.ToString("D");
        ctx3.TraceIdentifier = "also-not-a-guid";
        accessor.HttpContext = ctx3;

        writer.Stage(Guid.NewGuid(), "Test.EmptyGuid", "User", Guid.NewGuid());
        var generated3 = dbContext.AuditLogs.Local.Last().CorrelationId;
        Assert.True(generated3.HasValue && generated3.Value != Guid.Empty);
    }

    [Fact]
    public void AuditWriter_RedactsExtendedSecretKeys_WithoutBreakingCurrencyOrErrorCode()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(AuditWriter_RedactsExtendedSecretKeys_WithoutBreakingCurrencyOrErrorCode));
        var writer = new AuditWriter(dbContext, new FakeTimeProvider());

        var payload = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["access_token"] = "sec_access_1",
            ["refresh_token"] = "sec_refresh_2",
            ["id_token"] = "sec_id_3",
            ["jwt"] = "sec_jwt_4",
            ["security_stamp"] = "sec_stamp_5",
            ["password_hash"] = "sec_hash_6",
            ["signing_key"] = "sec_signing_7",
            ["smtp_password"] = "sec_smtp_8",
            ["api_key"] = "sec_api_9",
            ["connectionstring"] = "Server=prod;Password=sec_conn_10;",
            ["cookie"] = "sec_cookie_11",
            ["set-cookie"] = "sec_setcookie_12",
            ["currencyCode"] = "VND",
            ["errorCode"] = "COMMON.UNEXPECTED_ERROR"
        });

        writer.Stage(Guid.NewGuid(), "Test.ExtendedSecrets", "User", Guid.NewGuid(), null, payload);

        var sanitized = dbContext.AuditLogs.Local.Single().NewValueJson!;
        for (var i = 1; i <= 12; i++)
        {
            Assert.DoesNotContain($"sec_", sanitized, StringComparison.Ordinal);
        }
        Assert.Contains("\"currencyCode\":\"VND\"", sanitized, StringComparison.Ordinal);
        Assert.Contains("\"errorCode\":\"COMMON.UNEXPECTED_ERROR\"", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void Appsettings_SerilogConfig_BaseProductionAndDevelopmentAreValid()
    {
        var baseDir = AppContext.BaseDirectory;
        var baseJson = Path.Combine(baseDir, "appsettings.json");
        var devJson = Path.Combine(baseDir, "appsettings.Development.json");
        var prodJson = Path.Combine(baseDir, "appsettings.Production.json");

        Assert.True(File.Exists(baseJson), $"Missing {baseJson}");
        Assert.True(File.Exists(devJson), $"Missing {devJson}");
        Assert.True(File.Exists(prodJson), $"Missing {prodJson}");

        var prodConfig = new ConfigurationBuilder()
            .AddJsonFile(baseJson, optional: false)
            .AddJsonFile(prodJson, optional: false)
            .Build();

        Assert.Equal("Information", prodConfig["Serilog:MinimumLevel:Default"]);
        Assert.Equal("Warning", prodConfig["Serilog:MinimumLevel:Override:Microsoft.AspNetCore"]);
        Assert.Equal("Warning", prodConfig["Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore"]);
        Assert.Equal("Warning", prodConfig["Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore.Database.Command"]);
        Assert.Equal("Warning", prodConfig["Serilog:MinimumLevel:Override:Microsoft.AspNetCore.SignalR"]);
        Assert.Equal("Warning", prodConfig["Serilog:MinimumLevel:Override:Microsoft.AspNetCore.Http.Connections"]);
        Assert.Equal("Warning", prodConfig["Serilog:MinimumLevel:Override:System"]);
        Assert.Equal(
            "Serilog.Formatting.Compact.CompactJsonFormatter, Serilog.Formatting.Compact",
            prodConfig["Serilog:WriteTo:0:Args:formatter"]);
        Assert.Null(prodConfig["Serilog:WriteTo:0:Args:outputTemplate"]);

        // Ensure Serilog can actually construct the Production logger from appsettings without throwing
        var prodSink = new CapturingLogEventSink();
        using var prodLogger = new LoggerConfiguration()
            .ReadFrom.Configuration(prodConfig)
            .Enrich.FromLogContext()
            .WriteTo.Sink(prodSink)
            .CreateLogger();

        var corrId = Guid.NewGuid().ToString("D");
        using (Serilog.Context.LogContext.PushProperty(CorrelationIdConstants.LogPropertyName, corrId))
        {
            prodLogger.Information("Structured test message");
        }

        var compactLine = prodSink.FormatAllAsCompactJson().Trim();
        using var doc = JsonDocument.Parse(compactLine);
        Assert.True(doc.RootElement.TryGetProperty("@t", out _));
        Assert.Equal("Structured test message", doc.RootElement.GetProperty("@mt").GetString());
        Assert.Equal(corrId, doc.RootElement.GetProperty("CorrelationId").GetString());
        Assert.Equal("DatingWeb.Api", doc.RootElement.GetProperty("Application").GetString());

        // Development config uses human-readable outputTemplate, not CompactJsonFormatter
        var devConfig = new ConfigurationBuilder()
            .AddJsonFile(baseJson, optional: false)
            .AddJsonFile(devJson, optional: false)
            .Build();

        Assert.Equal("Console", devConfig["Serilog:WriteTo:0:Name"]);
        var outputTemplate = devConfig["Serilog:WriteTo:0:Args:outputTemplate"];
        Assert.False(string.IsNullOrWhiteSpace(outputTemplate));
        Assert.Contains("{CorrelationId}", outputTemplate, StringComparison.Ordinal);
        Assert.Contains("{Message:lj}", outputTemplate, StringComparison.Ordinal);
        Assert.Null(devConfig["Serilog:WriteTo:0:Args:formatter"]);

        using var devLogger = new LoggerConfiguration()
            .ReadFrom.Configuration(devConfig)
            .Enrich.FromLogContext()
            .CreateLogger();
        Assert.NotNull(devLogger);
    }
}
