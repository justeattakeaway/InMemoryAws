// Translated from behavioral/s3/check_s3_old_buckets_list_buckets_max_buckets_zero_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-list-buckets-max-buckets-zero-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsListBucketsMaxBucketsZeroRejected
{
    /// <summary>
    /// ListBuckets(MaxBuckets=0) is InvalidArgument (400) with S3's own message; MaxBuckets=1 on the
    /// same prefix returns one entry and a token.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-list-buckets-max-buckets-zero-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-m0-");
        var region = Regional(ctx);
        for (var i = 0; i < 2; i++)
        {
            await NewBucket(ctx, $"{tok}-{i}", region, exact: true);
        }

        // The .NET SDK validates no parameter ranges, as boto3 with parameter_validation=False.
        var raw = ctx.S3Client("us-east-1");
        await Poll(async () => (await ListAll(raw, tok)).Count, n => n == 2, timeoutS: 60.0, description: "both buckets list");

        var (code, status, message) = await S3Fidelity.BotoError(() => raw.ListBucketsAsync(new ListBucketsRequest { Prefix = tok, MaxBuckets = 0 }));
        Ensure(
            (code, status) == ("InvalidArgument", 400),
            $"MaxBuckets=0 must be rejected InvalidArgument/400; got {Py.Repr(code)}/{Py.Repr(status)}");
        Ensure(
            message == "Argument max-buckets must be an integer between 1 and 10000",
            $"InvalidArgument for MaxBuckets=0 must carry S3's own message; got {Py.Repr(message)}");
        var control = await raw.ListBucketsAsync(new ListBucketsRequest { Prefix = tok, MaxBuckets = 1 });
        var count = (control.Buckets ?? []).Count;
        Ensure(
            count == 1 && !string.IsNullOrEmpty(control.ContinuationToken),
            $"the positive control MaxBuckets=1 must return one entry and a token; got {count} entries, "
            + $"token={Py.Repr(!string.IsNullOrEmpty(control.ContinuationToken))}");
    }
}
