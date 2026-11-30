// Translated from behavioral/s3/check_s3_csv_get_and_head_with_a_malformed_version_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-and-head-with-a-malformed-version-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetAndHeadWithAMalformedVersionIdRejected
{
    private const string Check = "s3-csv-get-and-head-with-a-malformed-version-id-rejected";

    /// <summary>
    /// A VersionId S3 never minted is 400 on GetObject, HeadObject and GetObjectAttributes, not
    /// NoSuchVersion. GetObject and GetObjectAttributes carry a body, so their errors carry a
    /// modelled code and message; HEAD has none, so botocore surfaces only the bare status/reason.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-and-head-with-a-malformed-version-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-vid-", tags: S3CsvEstate.CheckTag(Check));
        var vid = (await S3CsvEstate.Seed(s3, bucket)).VersionId;

        var ctl = await S3CsvEstate.Read(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.VersionId = vid));
        Ensure(Py.Equal(ctl, (200, S3CsvEstate.Csv)), $"positive control: the real VersionId must read; got {Py.Repr(ctl)}");
        var headLen = (await S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r => r.VersionId = vid)).ContentLength;
        Ensure(
            headLen == S3CsvEstate.Csv.Length,
            $"positive control: HEAD by the real VersionId must report ContentLength {S3CsvEstate.Csv.Length}; got {headLen}");
        var attrsLen = (await Attributes(s3, bucket, vid)).ObjectSize;
        Ensure(
            attrsLen == S3CsvEstate.Csv.Length,
            "positive control: GetObjectAttributes by the real VersionId must report ObjectSize "
            + $"{S3CsvEstate.Csv.Length}; got {Py.Repr(attrsLen)}");

        var got = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.VersionId = BadVid));
        Ensure(
            got == ("InvalidArgument", 400, "Invalid version id specified"),
            $"a malformed VersionId must be 400 InvalidArgument 'Invalid version id specified'; got {Py.Repr(got)}");
        var head = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r => r.VersionId = BadVid));
        Ensure(
            head == ("400", 400, "Bad Request"),
            "HeadObject must also refuse the malformed VersionId with 400, but since HEAD carries no "
            + "body botocore surfaces only the bare status/reason, not InvalidArgument; "
            + $"got {Py.Repr(head)}");
        var attrs = await S3Fidelity.BotoError(() => Attributes(s3, bucket, BadVid));
        Ensure(
            attrs == ("InvalidArgument", 400, "Invalid version id specified"),
            "GetObjectAttributes carries a body like GetObject, so it must refuse the same malformed "
            + "VersionId the same way, not the bare-status HEAD form; got "
            + Py.Repr(attrs));
    }

    private const string BadVid = "not-a-real-version-id";

    private static Task<GetObjectAttributesResponse> Attributes(IAmazonS3 s3, string bucket, string versionId) =>
        s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = S3CsvEstate.Key,
            VersionId = versionId,
            ObjectAttributes = [ObjectAttributes.ObjectSize],
        });
}
