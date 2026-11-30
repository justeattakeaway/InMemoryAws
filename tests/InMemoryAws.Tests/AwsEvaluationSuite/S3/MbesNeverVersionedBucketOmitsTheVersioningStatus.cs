// Translated from behavioral/s3/check_mbes_never_versioned_bucket_omits_the_versioning_status.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-never-versioned-bucket-omits-the-versioning-status</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesNeverVersionedBucketOmitsTheVersioningStatus
{
    /// <summary>
    /// GetBucketVersioning on a never-versioned bucket OMITS Status; Enabled then Suspended round-trip.
    ///
    /// A never-versioned bucket has no Status key at all (not "Disabled", not ""), and no MFADelete
    /// key; once enabled it reports "Enabled", suspended "Suspended" — never back to the omission.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-never-versioned-bucket-omits-the-versioning-status")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "logs", versioned: false);

        // The .NET SDK reports an absent Status as "Off" and drops MFADelete; read the document itself.
        var body = await VersioningBody(ctx, bucket);
        Ensure(body.Count == 0, $"a never-versioned bucket must report no versioning keys at all; got {Py.Repr(body)}");

        var seen = new List<Dictionary<string, object?>>();
        foreach (var status in new[] { "Enabled", "Suspended" })
        {
            await S3Fidelity.PutVersioning(s3, bucket, status);
            seen.Add(await VersioningBody(ctx, bucket));
        }

        Ensure(
            Py.Equal(seen, new List<Dictionary<string, object?>> { new() { ["Status"] = "Enabled" }, new() { ["Status"] = "Suspended" } }),
            $"the bucket must report exactly the status set, with no MFADelete key; got {Py.Repr(seen)}");
    }

    /// <summary>GetBucketVersioning's members, as boto3 returns them (an element per member present).</summary>
    private static async Task<Dictionary<string, object?>> VersioningBody(FidelityContext ctx, string bucket)
    {
        var raw = System.Xml.Linq.XElement.Parse(await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "versioning"));
        return raw.Elements().ToDictionary(e => e.Name.LocalName, e => (object?)e.Value);
    }
}
