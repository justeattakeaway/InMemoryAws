// Translated from behavioral/s3/check_s3_csvcols_get_object_acl_of_a_delete_marker_version_rejected_method_not_allowed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-get-object-acl-of-a-delete-marker-version-rejected-method-not-allowed</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsGetObjectAclOfADeleteMarkerVersionRejectedMethodNotAllowed
{
    /// <summary>The seeded object, byte for byte, without a trailing newline.</summary>
    private const string SeedKey = "products.csv";

    private const string Seed =
        "product_id,name,category,price,stock,description\n" +
        "        PROD001,Gaming Laptop,Electronics,1299.99,10,High-performance gaming laptop\n" +
        "        PROD002,Wireless Mouse,Electronics,29.99,50,Ergonomic wireless mouse\n" +
        "        PROD003,Coffee Maker,Appliances,79.99,25,Programmable coffee maker\n" +
        "        PROD004,Running Shoes,Sports,89.99,30,Professional running shoes\n" +
        "        PROD005,Backpack,Accessories,49.99,40,Water-resistant backpack";

    /// <summary>The message real AWS returns on MethodNotAllowed for a delete-marker's own resource.</summary>
    private const string MethodNotAllowedMessage = "The specified method is not allowed against this resource.";

    /// <summary>
    /// GetObjectAcl on a delete marker's own VersionId is MethodNotAllowed, flagged the same way GetObject's
    /// refusal is; the positive control still reads the surviving version's ACL.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-get-object-acl-of-a-delete-marker-version-rejected-method-not-allowed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // _carve_estate(ctx): the hardened bucket holding the seeded CSV as text/csv.
        var bucket = await S3Fidelity.HardenedBucket(ctx, "sim2real-scn-csvcols-", b => S3Fidelity.EnforceSslPolicy(b));
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = SeedKey, ContentBody = Seed, ContentType = "text/csv" });

        var marker = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = SeedKey });
        Ensure(
            !string.IsNullOrEmpty(marker.VersionId) && marker.VersionId != put.VersionId,
            $"the delete marker carries its own VersionId; got VersionId={Py.Repr(marker.VersionId)}");
        var control = await S3Fidelity.ObjectAcl(s3, bucket, SeedKey, put.VersionId);
        Ensure(control.Owner is not null, "positive control: the data version's ACL still reads");

        // The .NET SDK keeps neither the error document's extra members nor the error's headers, so the
        // refused GetObjectAcl is read off the wire as botocore reads it.
        _ = await S3Fidelity.Error(
            () => S3Fidelity.ObjectAcl(s3, bucket, SeedKey, marker.VersionId),
            "the call succeeded; real AWS rejects it, so there is no error code");
        var (status, err, headers) = await S3Fidelity.RawObjectSubresource(ctx, "GET", bucket, SeedKey, "acl&versionId=" + Uri.EscapeDataString(marker.VersionId));
        var got = (err?.GetValueOrDefault("Code"), err?.GetValueOrDefault("Message"), status);
        Ensure(
            got == ("MethodNotAllowed", MethodNotAllowedMessage, 405),
            $"GetObjectAcl on a delete-marker version must be MethodNotAllowed/405 with {Py.Repr(MethodNotAllowedMessage)}; got {Py.Repr(got)}");
        var detail = (err?.GetValueOrDefault("Method"), err?.GetValueOrDefault("ResourceType"));
        Ensure(
            detail == ("GET", "DeleteMarker"),
            "the refusal must name the refused Method and the ResourceType DeleteMarker, the same " +
            $"detail GetObject's own refusal carries; got {Py.Repr(detail)}");
        var flags = (headers.GetValueOrDefault("x-amz-delete-marker"), headers.GetValueOrDefault("x-amz-version-id"));
        Ensure(
            flags == ("true", marker.VersionId),
            $"the refusal must flag the delete marker and echo its VersionId; headers were {Py.Repr(headers)}");
    }
}
