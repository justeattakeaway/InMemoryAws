// Translated from behavioral/s3/check_s3_old_buckets_list_buckets_malformed_continuation_token_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-list-buckets-malformed-continuation-token-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsListBucketsMalformedContinuationTokenRejected
{
    private const string BadTokenMsg = "The continuation token provided is incorrect";

    /// <summary>
    /// A ContinuationToken the service never issued is InvalidArgument (400) with S3's own message;
    /// the token it did issue resumes the listing at the second bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-list-buckets-malformed-continuation-token-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-tk-");
        var region = Regional(ctx);
        var made = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            made.Add(await NewBucket(ctx, $"{tok}-{i}", region, exact: true));
        }

        made.Sort(StringComparer.Ordinal);
        var s3 = ctx.S3Client("us-east-1");
        await Poll(async () => (await ListAll(s3, tok)).Count, n => n == 2, timeoutS: 60.0, description: "both buckets list");

        var (code, status, message) = await S3Fidelity.BotoError(() => s3.ListBucketsAsync(new ListBucketsRequest
        {
            Prefix = tok,
            MaxBuckets = 1,
            ContinuationToken = "not-a-real-token",
        }));
        Ensure(
            (code, status) == ("InvalidArgument", 400),
            $"an unissued ContinuationToken must be rejected InvalidArgument/400; got {Py.Repr(code)}/{Py.Repr(status)}");
        Ensure(
            message == BadTokenMsg,
            $"InvalidArgument for an unissued ContinuationToken must carry S3's own message; got {Py.Repr(message)}");
        var first = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = tok, MaxBuckets = 1 });
        var second = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = tok, MaxBuckets = 1, ContinuationToken = first.ContinuationToken });
        var got = (first.Buckets ?? []).Concat(second.Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(got.SequenceEqual(made), $"the positive control: the issued token must resume at the second bucket; got {Py.Repr(got)}");
    }
}
