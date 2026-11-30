// Translated from behavioral/s3/check_s3_txtsim_cli_cp_to_stdout_matches_sdk_get.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-cli-cp-to-stdout-matches-sdk-get</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimCliCpToStdoutMatchesSdkGet
{
    private static byte[] Body => "sample text file uploaded to S3."u8.ToArray();

    /// <summary>
    /// `list-objects-v2 --query "Contents[?ends_with(Key,'.txt')]|[0].Key"` must pick the lone
    /// .txt key over a sibling .csv, and the `aws s3 cp -` that follows — a HeadObject then a
    /// (possibly ranged) GET, not a GetObject — must agree with the SDK on both length and bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-cli-cp-to-stdout-matches-sdk-get")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-target");
        var s3 = ctx.S3;
        await Put(s3, name, "notes.csv", "a,b\n1,2\n"u8.ToArray());
        await Put(s3, name, "dev_data.txt", Body);

        // `aws s3api list-objects-v2 --bucket <name> --query "Contents[?ends_with(Key, '.txt')]|[0].Key"
        // --output text` is this ListObjectsV2 (the CLI follows every page), filtered as JMESPath filters it.
        var listed = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = name, ContinuationToken = token });
            listed.AddRange((page.S3Objects ?? []).Select(o => o.Key));
            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
        var sel = listed.FirstOrDefault(k => k.EndsWith(".txt", StringComparison.Ordinal)) ?? "None";
        Ensure(sel == "dev_data.txt", $"the CLI's .txt selection must pick 'dev_data.txt' over the .csv; it printed {Py.Repr(sel + "\n")}");

        var head = await s3.GetObjectMetadataAsync(name, "dev_data.txt");
        // `aws s3 cp s3://<name>/dev_data.txt -`: HeadObject, then ranged GetObjects.
        var cp = await S3Fidelity.CliDownload(s3, name, "dev_data.txt");
        var sdk = await S3Fidelity.GetBytes(s3, name, "dev_data.txt");
        Ensure(
            head.ContentLength == Body.Length && Body.Length == cp.Length && cp.Length == sdk.Length,
            $"HeadObject's ContentLength ({head.ContentLength}) must agree with the seeded size "
            + $"({Body.Length}), the CLI's streamed length ({cp.Length}) and the SDK's ({sdk.Length})");
        Ensure(
            cp.AsSpan().SequenceEqual(sdk) && sdk.AsSpan().SequenceEqual(Body),
            $"the CLI and the SDK must both return the seeded bytes {Py.Repr(Body)}; the CLI printed {Py.Repr(cp)} and the SDK read {Py.Repr(sdk)}");
    }
}
