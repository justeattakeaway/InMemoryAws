// Translated from behavioral/s3/check_forged_continuation_token_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Listing;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.forged-continuation-token-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ForgedContinuationTokenRejected
{
    /// <summary>
    /// A continuation token the service never issued fails InvalidArgument with AWS's exact
    /// message, not a silent wrong page; the genuine token from page one resumes a delimited listing
    /// exactly where page one ended.
    /// </summary>
    [Test]
    [DisplayName("s3.forged-continuation-token-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await S3Fidelity.TagBucket(s3, bucket, "forged-continuation-token-rejected");
        foreach (var d in new[] { "alpha/", "bravo/", "charlie/" })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = d + "x.txt", ContentBody = "x" });
        }

        var first = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/", MaxKeys = 1 });
        Ensure(Prefixes(first).SequenceEqual(["alpha/"]), $"page 1 was {Py.Repr(Prefixes(first))}");
        var token = first.NextContinuationToken;
        Ensure(!string.IsNullOrEmpty(token), $"a truncated page must carry NextContinuationToken; got {Py.Repr(first.IsTruncated)}");

        var refusal = await S3Fidelity.BotoError(() => s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/", ContinuationToken = "bravo/" }));
        Ensure(
            refusal == ("InvalidArgument", 400, "The continuation token provided is incorrect"),
            $"a forged token (a plain key) returned {Py.Repr(refusal.Code)}/{Py.Repr(refusal.Status)}/{Py.Repr(refusal.Message)}, expected InvalidArgument/400/\"The continuation token provided is incorrect\"");

        var second = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/", MaxKeys = 1, ContinuationToken = token });
        Ensure(Prefixes(second).SequenceEqual(["bravo/"]), $"positive control: the issued token must resume at bravo/; got {Py.Repr(Prefixes(second))}");
        Ensure(second.ContinuationToken == token, $"the response echoes ContinuationToken={Py.Repr(second.ContinuationToken)}");
    }
}
