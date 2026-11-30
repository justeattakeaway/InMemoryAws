// Translated from behavioral/s3/check_presigned_get_of_a_delete_marker_version_rejected_while_the_data_version_url_serves.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.presigned-get-of-a-delete-marker-version-rejected-while-the-data-version-url-serves</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedGetOfADeleteMarkerVersionRejectedWhileTheDataVersionUrlServes
{
    private const string Check = "presigned-get-of-a-delete-marker-version-rejected-while-the-data-version-url-serves";
    private const string Key = "reports/quarterly.txt";
    private static readonly byte[] Bytes = "quarterly totals: 1204 units\n"u8.ToArray();

    /// <summary>
    /// A presigned GET naming a delete marker's version id is refused 405 MethodNotAllowed on the
    /// marker, a presigned GET of the data version still serves its bytes, and removing the marker
    /// makes the versionless presigned GET serve them again.
    /// </summary>
    [Test]
    [DisplayName("s3.presigned-get-of-a-delete-marker-version-rejected-while-the-data-version-url-serves")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Client(pathStyle: true);

        // us-east-1 is the one Region whose CreateBucket takes no LocationConstraint.
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-psdm-", s3);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        var dataVersion = (await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Bytes),
            ContentType = "text/plain",
        })).VersionId;
        var deleted = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key });
        Ensure(deleted.DeleteMarker == "true", $"a versioned DELETE did not report a marker: {Py.Repr(deleted.DeleteMarker)}");
        var markerVersion = deleted.VersionId;
        Ensure(markerVersion != dataVersion, "the delete marker reused the data version's id");

        string Presign(string? versionId = null)
        {
            var query = new List<KeyValuePair<string, string>>();
            if (versionId is not null)
            {
                query.Add(new("versionId", versionId));
            }

            return S3Fidelity.Presign(ctx, "GET", bucket, Key, 600, query: query, pathStyle: true);
        }

        var (status, headers, body) = await S3Fidelity.Send(ctx, "GET", Presign(markerVersion));
        Ensure(status == 405, $"a presigned GET of the marker's version answered {status}: {S3Fidelity.Head(body, 300)}");
        var err = S3Fidelity.XmlFields(body) ?? throw Fail($"the refusal is not an XML document: {S3Fidelity.Head(body, 300)}");
        var got = (err.GetValueOrDefault("Code"), err.GetValueOrDefault("Message"), err.GetValueOrDefault("Method"), err.GetValueOrDefault("ResourceType"));
        var expected = ("MethodNotAllowed", "The specified method is not allowed against this resource.", "GET", "DeleteMarker");
        Ensure(got == expected, $"the marker GET was refused with {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var marked = (headers.GetValueOrDefault("x-amz-delete-marker"), headers.GetValueOrDefault("x-amz-version-id") == markerVersion);
        Ensure(
            marked == ("true", true),
            $"the 405 carried x-amz-delete-marker {Py.Repr(marked.Item1)}; version header names the marker: {(marked.Item2 ? "True" : "False")}");

        (status, _, body) = await S3Fidelity.Send(ctx, "GET", Presign(dataVersion));
        Ensure(
            status == 200 && body.SequenceEqual(Bytes),
            $"a presigned GET of the data version answered {status} with {Py.Repr(body.Take(80).ToArray())}, expected its bytes");

        (status, headers, body) = await S3Fidelity.Send(ctx, "GET", Presign());
        err = S3Fidelity.XmlFields(body) ?? throw Fail($"the refusal is not an XML document: {S3Fidelity.Head(body, 300)}");
        var behind = (status, err.GetValueOrDefault("Code"), err.GetValueOrDefault("Message"), headers.GetValueOrDefault("x-amz-delete-marker"));
        Ensure(
            behind == (404, "NoSuchKey", "The specified key does not exist.", "true"),
            $"a versionless presigned GET behind the marker answered {Py.Repr(behind)}");

        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key, VersionId = markerVersion });
        (status, headers, body) = await S3Fidelity.Send(ctx, "GET", Presign());
        var servesData = headers.GetValueOrDefault("x-amz-version-id") == dataVersion;
        Ensure(
            status == 200 && body.SequenceEqual(Bytes) && servesData,
            $"after removing the marker the versionless presigned GET answered {status} with " +
            $"{Py.Repr(body.Take(80).ToArray())}; serves the data version: {(servesData ? "True" : "False")}");
    }
}
