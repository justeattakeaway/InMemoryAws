#pragma warning disable CA2255
using System.Runtime.CompilerServices;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace InMemoryAws.Tests;

internal static class TracerProviderInitializer
{
    // Stored to prevent garbage collection; disposed on process exit.
    internal static TracerProvider? TracerProvider;

    [ModuleInitializer]
    public static void Initialize()
    {
        AwsSdkTracing.Install();

        // Spans are only free when no ActivityListener subscribes to them. TUnit's HTML/JSON
        // reporters and TUnit.OpenTelemetry register process-wide listeners by default, which
        // would allocate and serialize hundreds of thousands of spans across the 4,000+ tests.
        // Keep tracing and HTML span collection opt-in (enabled when OTLP export, explicit test
        // tracing, or --report-html is requested).
        if (!ShouldEnableTestTracing())
        {
            SetDefaultEnv("TUNIT_DISABLE_HTML_REPORTER", "true");
            SetDefaultEnv("TUNIT_DISABLE_JSON_REPORT", "true");
            SetDefaultEnv("TUNIT_OTEL_AUTOSTART", "false");
            SetDefaultEnv("TUNIT_OTEL_RECEIVER", "false");
            return;
        }

        TracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource("InMemoryAws")
            .AddSource(AwsSdkTracing.SourceNamePattern)
            .AddSource(WaitingTestBase.ActivitySourceName)
            .Build();
    }

    private static bool ShouldEnableTestTracing()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT")))
        {
            return true;
        }

        var flag = Environment.GetEnvironmentVariable("INMEMORYAWS_ENABLE_TEST_TRACING");
        if (string.Equals(flag, "1", StringComparison.Ordinal)
            || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var arg in Environment.GetCommandLineArgs())
        {
            if (string.Equals(arg, "--report-html", StringComparison.OrdinalIgnoreCase)
                || string.Equals(arg, "--report-html-filename", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void SetDefaultEnv(string name, string value)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name)))
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }
}
