using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the replication refusal checks share: their versioned buckets, a teardown that tolerates a
/// resource already gone, PutBucketReplication retried while the new role propagates, and the read
/// that waits for a deleted configuration to stop reading back.
/// </summary>
internal static class ReplicationRefusals
{
    /// <summary><c>_new_versioned_bucket(ctx, s3, prefix)</c>: tagged with the check, versioning enabled.</summary>
    public static async Task<string> NewVersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix, string check)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await S3Fidelity.TagBucket(s3, name, check);
        await S3Fidelity.EnableVersioning(s3, name);
        return name;
    }

    /// <summary><c>_teardown(undo, *gone)</c>: <paramref name="undo"/>, ignoring the given refusal codes.</summary>
    public static async Task Teardown(Func<Task> undo, params string[] gone)
    {
        try
        {
            await undo();
        }
        catch (AmazonS3Exception e) when (gone.Contains(e.ErrorCode))
        {
        }
    }

    /// <summary><c>_refused(fn)</c>: the (code, message) of the refusal <paramref name="call"/> meets.</summary>
    public static Task<(string? Code, string? Message)> Refused(Func<Task> call) =>
        S3Fidelity.ErrorPair(call, "the call was accepted where a refusal was expected");

    /// <summary>
    /// <c>_until_accepted(ctx, put)</c>: <paramref name="put"/> once the new role is usable by S3,
    /// retried on InvalidArgument and AccessDenied (IAM propagation has no readable condition).
    /// </summary>
    public static async Task UntilAccepted(FidelityContext ctx, Func<Task> put)
    {
        var clock = FidelityTime.StartNew();
        var budget = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 120.0));
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                await put();
                return;
            }
            catch (AmazonS3Exception e) when (e.ErrorCode is "InvalidArgument" or "AccessDenied" && attempt < 9 && clock.Elapsed.TotalSeconds <= budget)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 10.0)));
        }
    }

    /// <summary><c>_until_gone(ctx, s3, bucket)</c>: GetBucketReplication's refusal once the deleted configuration no longer reads back.</summary>
    public static async Task<(string? Code, string? Message)> UntilGone(FidelityContext ctx, string bucket)
    {
        var clock = FidelityTime.StartNew();
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 120.0));
        while (true)
        {
            var (status, code, message) = await S3Fidelity.Raw(ctx, "GET", $"{bucket}?replication");
            if (status >= 300)
            {
                return (code, message);
            }

            Ensure(clock.Elapsed.TotalSeconds <= budget, "the deleted replication configuration still reads back");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
