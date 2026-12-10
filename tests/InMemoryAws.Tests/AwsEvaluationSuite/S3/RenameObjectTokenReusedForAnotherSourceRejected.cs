// Translated from behavioral/s3/check_rename_object_token_reused_for_another_source_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.rename-object-token-reused-for-another-source-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RenameObjectTokenReusedForAnotherSourceRejected
{
    private const string Inconsistent =
        "Parameters on this idempotent request are inconsistent with parameters used in previous " +
        "request(s).";

    private static readonly (string, string) Absent = ("NoSuchKey", "The specified key does not exist.");

    /// <summary>
    /// A RenameObject client token binds its source key: reusing it to move another source onto the
    /// same destination is refused with IdempotentParameterMismatch (400) and moves nothing, while
    /// repeating it with its original source is not refused as a mismatch.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_RenameObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.rename-object-token-reused-for-another-source-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var s3 = ctx.S3;
        // _directory_bucket: the first zone of the region (DescribeAvailabilityZones, sorted) that accepts one.
        var stem = FidelityContext.UniqueName("sim2real-rn-").ToLowerInvariant().TrimEnd('-');
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, stem, S3Fidelity.AvailabilityZoneIds(ctx).Order(StringComparer.Ordinal));

        const string first = "inbox/first.txt";
        const string second = "inbox/second.txt";
        const string target = "filed/current.txt";
        foreach (var (key, data) in new[] { (first, "first draft\n"), (second, "second draft\n") })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = data });
        }

        var token = FidelityContext.UniqueName("rename-token-");
        await s3.RenameObjectAsync(new RenameObjectRequest { BucketName = bucket, Key = target, RenameSource = first, ClientToken = token });
        var moved = await Body(s3, bucket, target);
        Ensure(moved == "first draft\n", $"the renamed destination holds {Py.Repr(moved)}");
        var gone = await Refusal(() => s3.GetObjectAsync(bucket, first));
        Ensure((gone.Code, gone.Message) == Absent, $"the renamed source still reads, or reads as {gone}");

        var (code, message, status) = await Refusal(() => s3.RenameObjectAsync(new RenameObjectRequest
        {
            BucketName = bucket, Key = target, RenameSource = second, ClientToken = token,
        }));
        Ensure(code == "IdempotentParameterMismatch" && status == 400,
            $"reusing the token for another source gave ({Py.Repr(code)}, {status})");
        Ensure(message == Inconsistent, $"refusal message was {Py.Repr(message)}");

        var unchanged = await Body(s3, bucket, target);
        Ensure(unchanged == "first draft\n", $"the refused rename overwrote the destination: {Py.Repr(unchanged)}");
        var kept = await Body(s3, bucket, second);
        Ensure(kept == "second draft\n", $"the refused rename disturbed its source: {Py.Repr(kept)}");

        // The same token with its original source is a retry of the first rename, not a mismatch.
        var replay = await FidelityContext.CaptureError(() => s3.RenameObjectAsync(new RenameObjectRequest
        {
            BucketName = bucket, Key = target, RenameSource = first, ClientToken = token,
        }));
        Ensure(replay?.Code != "IdempotentParameterMismatch",
            "repeating the rename with its own token and source was refused as a mismatch");
        var retried = await Body(s3, bucket, target);
        Ensure(retried == "first draft\n", $"the repeated rename changed the destination: {Py.Repr(retried)}");
        var still = await Body(s3, bucket, second);
        Ensure(still == "second draft\n", $"the repeated rename disturbed the other source: {Py.Repr(still)}");

        // The same move under a token of its own goes through and replaces the destination.
        await s3.RenameObjectAsync(new RenameObjectRequest
        {
            BucketName = bucket, Key = target, RenameSource = second, ClientToken = FidelityContext.UniqueName("rename-token-"),
        });
        var replaced = await Body(s3, bucket, target);
        Ensure(replaced == "second draft\n", $"after a fresh-token rename the destination holds {Py.Repr(replaced)}");
        var vacated = await Refusal(() => s3.GetObjectAsync(bucket, second));
        Ensure((vacated.Code, vacated.Message) == Absent, $"the second source still reads, or reads as {vacated}");
    }

    private static async Task<string> Body(IAmazonS3 s3, string bucket, string key) =>
        System.Text.Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, bucket, key));

    /// <summary>(code, message, HTTP status) of the ClientError fn raises; a success raises instead.</summary>
    private static async Task<(string? Code, string? Message, int Status)> Refusal(Func<Task> fn)
    {
        var error = await S3Fidelity.Error(fn, "the call was expected to be refused but succeeded");
        return (error.Code, error.Message, (int)error.StatusCode);
    }
}
