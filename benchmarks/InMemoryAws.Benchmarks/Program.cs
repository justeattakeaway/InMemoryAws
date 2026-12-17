// Request-path benchmarks for the library and the server. Run from the repository root:
//
//   dotnet run -c Release --project benchmarks/InMemoryAws.Benchmarks -- --filter '*'
//
// Compare allocated bytes per operation (exact) and mean time (within its error) between two
// commits. Benchmarks run in-process, so no separate benchmark project is generated and built.

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using InMemoryAws.Benchmarks;

var config = DefaultConfig.Instance
    .AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance).WithWarmupCount(5).WithIterationCount(20));

if (args.Length > 0 && string.Equals(args[0], "--profile", StringComparison.OrdinalIgnoreCase))
{
    return await ScenarioProfiler.RunAsync(args);
}

BenchmarkSwitcher.FromAssembly(typeof(WireBenchmarks).Assembly).Run(args, config);
return 0;
