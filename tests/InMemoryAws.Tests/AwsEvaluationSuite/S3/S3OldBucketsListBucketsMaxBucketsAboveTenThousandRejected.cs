// Translated from behavioral/s3/check_s3_old_buckets_list_buckets_max_buckets_above_ten_thousand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-list-buckets-max-buckets-above-ten-thousand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsListBucketsMaxBucketsAboveTenThousandRejected
{
    /// <summary>
    /// ListBuckets(MaxBuckets=10001) is InvalidArgument (400) with S3's message; MaxBuckets=10000,
    /// the documented upper bound, is accepted and lists the check's bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-list-buckets-max-buckets-above-ten-thousand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await NewBucket(ctx, "sim2real-scn-oldb-mx-", Regional(ctx));
        // The .NET SDK validates no parameter ranges, as boto3 with parameter_validation=False.
        var raw = ctx.S3Client("us-east-1");
        await Poll(async () => (await ListAll(raw, name)).Count, n => n == 1, timeoutS: 60.0, description: $"{name} lists");

        var (code, status, message) = await S3Fidelity.BotoError(() => raw.ListBucketsAsync(new ListBucketsRequest { Prefix = name, MaxBuckets = 10001 }));
        Ensure(
            (code, status) == ("InvalidArgument", 400),
            $"MaxBuckets=10001 must be rejected InvalidArgument/400; got {Py.Repr(code)}/{Py.Repr(status)}");
        Ensure(
            message == "Argument max-buckets must be an integer between 1 and 10000",
            $"InvalidArgument for MaxBuckets=10001 must carry S3's own message; got {Py.Repr(message)}");
        var control = ((await raw.ListBucketsAsync(new ListBucketsRequest { Prefix = name, MaxBuckets = 10000 })).Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(control.SequenceEqual([name]), $"the positive control MaxBuckets=10000 must list {Py.Repr(name)}; got {Py.Repr(control)}");
    }
}
