// Translated from behavioral/s3/check_s3_csv_get_if_none_match_on_the_current_etag_rejected_not_modified.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-if-none-match-on-the-current-etag-rejected-not-modified</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetIfNoneMatchOnTheCurrentEtagRejectedNotModified
{
    private const string Check = "s3-csv-get-if-none-match-on-the-current-etag-rejected-not-modified";

    /// <summary>
    /// GetObject with If-None-Match on the current ETag is 304 Not Modified, naming the version.
    ///
    /// A cache revalidating the CSV it already holds gets 304 with no body and x-amz-version-id
    /// naming the version it still holds; a non-matching ETag is the control and must return the CSV.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-if-none-match-on-the-current-etag-rejected-not-modified")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-inm-", tags: S3CsvEstate.CheckTag(Check));
        var vid = (await S3CsvEstate.Seed(s3, bucket)).VersionId;
        var etag = (await s3.GetObjectMetadataAsync(bucket, S3CsvEstate.Key)).ETag;
        var ctl = await S3CsvEstate.Read(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.EtagToNotMatch = "\"00000000000000000000000000000000\""));
        Ensure(Py.Equal(ctl, (200, S3CsvEstate.Csv)), $"positive control: a non-matching If-None-Match must read; got {Py.Repr(ctl)}");
        var (code, status, _) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.EtagToNotMatch = etag));
        Ensure((code, status) == ("304", 304), $"If-None-Match on the current ETag must be 304; got {Py.Repr(code)}/{Py.Repr(status)}");
        // botocore keeps the 304's headers; the .NET SDK doesn't, so the request is sent again over raw HTTP.
        var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, S3CsvEstate.Key, headers: new Dictionary<string, string> { ["If-None-Match"] = etag });
        Ensure(
            raw.Header("x-amz-version-id") == vid,
            $"the 304 must name the current version {Py.Repr(vid)}; got {Py.Repr(raw.Header("x-amz-version-id"))}");
    }
}
