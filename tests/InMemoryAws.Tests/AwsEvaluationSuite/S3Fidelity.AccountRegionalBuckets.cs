using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the account-regional bucket namespace checks share.</summary>
public static class S3AccountRegionalBuckets
{
    /// <summary>
    /// <c>_create_args(ctx, bucket)</c>: a CreateBucket request in the check's region with
    /// <c>BucketNamespace="account-regional"</c>.
    /// </summary>
    public static PutBucketRequest CreateRequest(FidelityContext ctx, string bucket)
    {
        var request = S3Fidelity.CreateBucketRequest(ctx, bucket);
        request.BucketNamespace = BucketNamespace.AccountRegional;
        return request;
    }

    /// <summary><c>_refused(call)</c>: (code, message) of the refusal; an accepted create fails the check.</summary>
    public static Task<(string? Code, string? Message)> Refused(IAmazonS3 s3, PutBucketRequest request) =>
        S3Fidelity.ErrorPair(() => s3.PutBucketAsync(request), "the request was accepted");

    /// <summary>
    /// <c>_poll(read, done, what, ctx)</c>: reads every second until <paramref name="done"/> holds, within
    /// the check's budget; fails naming the last value.
    /// </summary>
    public static async Task<T> Poll<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(done);
        var limit = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > limit)
            {
                throw Fail($"{what} never settled; last read {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
