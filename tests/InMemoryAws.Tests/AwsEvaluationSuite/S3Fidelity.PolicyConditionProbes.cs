using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the bucket-policy condition-key checks share: the one-statement Deny policies they put, the
/// message S3 refuses a request under one with, and their bounded wait for a policy change to be enforced.
/// </summary>
public static class S3PolicyConditionProbes
{
    /// <summary><c>_ENFORCE_S</c>: upper bound on how long a new or removed bucket policy may take to be enforced, in seconds.</summary>
    private const double EnforceSeconds = 90.0;

    /// <summary><c>_MAX_PROBES</c>: at most this many calls per wait; a policy is enforced within a few of them.</summary>
    private const int MaxProbes = 25;

    /// <summary><c>caller.split(":")[1]</c>: the partition of the calling principal's ARN.</summary>
    public static string Partition(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.CallerArn.Split(':')[1];
    }

    /// <summary>
    /// A policy of one statement denying the account's root <paramref name="action"/> on
    /// <paramref name="resource"/> (what follows <c>arn:{partition}:s3:::</c>), under <paramref name="condition"/> if given.
    /// </summary>
    public static string DenyPolicy(FidelityContext ctx, string sid, string action, string resource, JsonObject? condition = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var partition = Partition(ctx);
        var statement = new JsonObject
        {
            ["Sid"] = sid,
            ["Effect"] = "Deny",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
            ["Action"] = action,
            ["Resource"] = $"arn:{partition}:s3:::{resource}",
        };
        if (condition is not null)
        {
            statement["Condition"] = condition;
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) }.ToJsonString();
    }

    /// <summary>The message S3 gives the caller for <paramref name="action"/> on <paramref name="resource"/> under an explicit Deny.</summary>
    public static string DenialMessage(FidelityContext ctx, string action, string resource)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return $"User: {ctx.CallerArn} is not authorized to perform: {action} on resource: " +
            $"\"arn:{Partition(ctx)}:s3:::{resource}\" with an explicit deny in a resource-based policy";
    }

    /// <summary><c>_outcome(fn)</c>: ('OK', result) when the call succeeds, else (error code, error message).</summary>
    public static async Task<(string? Code, string? Message, T? Result)> Outcome<T>(Func<Task<T>> call)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(call);
        return error is null ? ("OK", null, result) : (error.Code, error.Message, null);
    }

    /// <summary>
    /// <c>_until(ctx, probe, done, what, streak=...)</c>: calls <paramref name="probe"/> every 2 s until
    /// <paramref name="done"/> holds <paramref name="streak"/> times in a row, within <c>_ENFORCE_S</c>,
    /// <c>_MAX_PROBES</c> calls and the check's time left.
    /// </summary>
    public static async Task<T> Until<T>(FidelityContext ctx, Func<Task<T>> probe, Func<T, bool> done, string what, int streak = 1)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(done);
        var cap = Math.Max(5.0, Math.Min(EnforceSeconds, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var held = 0;
        object? last = null;
        for (var i = 0; i < MaxProbes; i++)
        {
            var result = await probe();
            last = result;
            held = done(result) ? held + 1 : 0;
            if (held >= streak)
            {
                return result;
            }

            if (clock.Elapsed.TotalSeconds > cap)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"{what}: not reached within {cap:F0}s or {MaxProbes} calls, last result {Py.Repr(last)}");
    }
}
