namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the bucket policy condition ports share: waiting for a policy just written to be enforced, and
/// S3's message for a request an explicit deny of the bucket policy refuses.
/// </summary>
public static class S3PolicyConditions
{
    /// <summary>
    /// <c>_until_denied(ctx, attempt)</c>: repeats <paramref name="attempt"/> (numbered from 1; it returns
    /// what it was answered, for the failure message) until two answers in a row are AccessDenied, so a
    /// policy just written is in force before the graded request.
    /// </summary>
    public static async Task UntilDenied(FidelityContext ctx, Func<int, Task<string>> attempt, Func<double, string, string> whenTimedOut)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(whenTimedOut);
        var budget = Math.Max(5.0, Math.Min(30.0, ctx.TimeLeftSeconds - 10.0));
        var clock = FidelityTime.StartNew();
        var (streak, n) = (0, 0);
        while (streak < 2)
        {
            n++;
            var last = string.Empty;
            var error = await FidelityContext.CaptureError(async () => last = await attempt(n));
            if (error is null)
            {
                streak = 0;
            }
            else
            {
                last = S3Fidelity.Repr((error.Code, error.Message));
                streak = error.Code == "AccessDenied" ? streak + 1 : 0;
            }

            if (streak < 2)
            {
                FidelityAssert.Ensure(clock.Elapsed.TotalSeconds <= budget, whenTimedOut(budget, last));
                await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
            }
        }
    }

    /// <summary>The AccessDenied a request of the account's own meets under an explicit deny of the bucket policy.</summary>
    public static (string? Code, string? Message) ExplicitDeny(FidelityContext ctx, string action, string bucket, string key)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return (
            "AccessDenied",
            $"User: {ctx.CallerArn} is not authorized to perform: {action} on resource: "
            + $"\"arn:aws:s3:::{bucket}/{key}\" with an explicit deny in a resource-based policy");
    }
}
