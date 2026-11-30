// Translated from behavioral/s3/check_s3_csv_get_object_tag_count_follows_the_object_tag_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-object-tag-count-follows-the-object-tag-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetObjectTagCountFollowsTheObjectTagSet
{
    /// <summary>
    /// GetObject on the CSV omits TagCount while it is untagged, reports 2 after PutObjectTagging and
    /// omits it again after DeleteObjectTagging, with the body and VersionId unchanged throughout.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-object-tag-count-follows-the-object-tag-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-tag-");
        var version = (await S3CsvEstate.Seed(s3, bucket)).VersionId;

        var untagged = await Get(ctx, bucket);
        Ensure(
            Py.Equal(untagged, ((int?)null, S3CsvEstate.Csv, version)),
            $"an untagged object's GET must carry no TagCount; got (TagCount, body, VersionId) {Py.Repr(untagged)}");

        var put = await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = S3CsvEstate.Key,
            Tagging = new Tagging { TagSet = [new Tag { Key = "dataset", Value = "people" }, new Tag { Key = "owner", Value = "analytics" }] },
        });
        Ensure(
            put.VersionId == version,
            $"tagging must address the current version {Py.Repr(version)}, not mint one; got {Py.Repr(put.VersionId)}");
        var tagged = await Get(ctx, bucket);
        Ensure(
            Py.Equal(tagged, (2, S3CsvEstate.Csv, version)),
            $"after tagging two keys GET must report TagCount 2 on the same bytes and version; got {Py.Repr(tagged)}");
        // The .NET SDK's HeadObject response has no TagCount; botocore reads x-amz-tagging-count.
        var head = await S3Fidelity.RawObject(ctx, HttpMethod.Head, bucket, S3CsvEstate.Key);
        Ensure(head.Header("x-amz-tagging-count") == "2", $"HeadObject must agree on TagCount 2; got {Py.Repr(head.Header("x-amz-tagging-count"))}");
        var versions = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = S3CsvEstate.Key })).Versions
            .Where(v => v.IsDeleteMarker != true).Select(v => v.VersionId).ToList();
        Ensure(versions.SequenceEqual([version]), $"tagging must not add a version; listed {Py.Repr(versions)}");

        await s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = S3CsvEstate.Key });
        var cleared = await Get(ctx, bucket);
        Ensure(
            Py.Equal(cleared, ((int?)null, S3CsvEstate.Csv, version)),
            $"after DeleteObjectTagging GET must carry no TagCount again; got {Py.Repr(cleared)}");
    }

    /// <summary>
    /// <c>_get(s3, bucket)</c>: (TagCount or None, body bytes, VersionId) of an unqualified GetObject on
    /// the CSV; TagCount read from <c>x-amz-tagging-count</c>, so an absent one is None, not 0.
    /// </summary>
    private static async Task<(int?, byte[], string?)> Get(FidelityContext ctx, string bucket)
    {
        using var resp = await ctx.S3.GetObjectAsync(bucket, S3CsvEstate.Key);
        var body = await S3Fidelity.ReadBody(resp);
        var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, S3CsvEstate.Key);
        var count = raw.Header("x-amz-tagging-count") is { } text ? int.Parse(text, System.Globalization.CultureInfo.InvariantCulture) : (int?)null;
        return (count, body, resp.VersionId);
    }
}
