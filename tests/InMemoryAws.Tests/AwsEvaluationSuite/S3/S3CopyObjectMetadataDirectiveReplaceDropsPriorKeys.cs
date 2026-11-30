// Translated from behavioral/s3/check_s3_copy_object_metadata_directive_replace_drops_prior_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-copy-object-metadata-directive-replace-drops-prior-keys</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CopyObjectMetadataDirectiveReplaceDropsPriorKeys
{
    private static byte[] Body => "deal_id,merchant_id,status\nD1,M1,ACTIVE\n"u8.ToArray();

    private static Dictionary<string, string> OriginalMetadata => new(StringComparer.Ordinal) { ["origin"] = "legacy", ["batch"] = "7" };

    /// <summary>
    /// CopyObject with MetadataDirective=COPY carries user metadata verbatim, while REPLACE makes
    /// the supplied set the only metadata (prior keys dropped, body unchanged) and the owner holds
    /// exactly FULL_CONTROL.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-copy-object-metadata-directive-replace-drops-prior-keys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-syncsrc-");
        var dst = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-syncdst-");

        var put = new PutObjectRequest { BucketName = src, Key = "deals.csv", InputStream = new MemoryStream(Body), ContentType = "text/csv" };
        foreach (var (name, value) in OriginalMetadata)
        {
            put.Metadata.Add(name, value);
        }

        await s3.PutObjectAsync(put);
        var seeded = S3Fidelity.UserMetadata((await s3.GetObjectMetadataAsync(src, "deals.csv")).Metadata);
        Ensure(
            Py.Equal(seeded, OriginalMetadata),
            $"setup put two metadata keys but HeadObject on the source reports {Py.Repr(seeded)}");

        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = src,
            SourceKey = "deals.csv",
            DestinationBucket = dst,
            DestinationKey = "copied/deals.csv",
            MetadataDirective = S3MetadataDirective.COPY,
        });
        var copiedHead = await s3.GetObjectMetadataAsync(dst, "copied/deals.csv");
        var copied = S3Fidelity.UserMetadata(copiedHead.Metadata);
        Ensure(
            Py.Equal(copied, OriginalMetadata),
            $"MetadataDirective=COPY must carry the source metadata across verbatim; got {Py.Repr(copied)}");
        Ensure(
            copiedHead.Headers.ContentType == "text/csv",
            $"MetadataDirective=COPY must carry ContentType across; got {Py.Repr(copiedHead.Headers.ContentType)}");

        var replace = new CopyObjectRequest
        {
            SourceBucket = src,
            SourceKey = "deals.csv",
            DestinationBucket = dst,
            DestinationKey = "migrated/deals.csv",
            MetadataDirective = S3MetadataDirective.REPLACE,
            CannedACL = S3CannedACL.BucketOwnerFullControl,
        };
        replace.Metadata.Add("migrated", "true");
        await s3.CopyObjectAsync(replace);
        var replaced = S3Fidelity.UserMetadata((await s3.GetObjectMetadataAsync(dst, "migrated/deals.csv")).Metadata);
        Ensure(
            Py.Equal(replaced, new Dictionary<string, string> { ["migrated"] = "true" }),
            $"MetadataDirective=REPLACE must make the supplied metadata the ONLY metadata; got {Py.Repr(replaced)} -- the prior keys "
            + $"{Py.Repr(OriginalMetadata.Keys.Order(StringComparer.Ordinal).ToList())} were merged in rather than dropped");
        Ensure(
            !replaced.ContainsKey("origin") && !replaced.ContainsKey("batch"),
            $"the replaced object still carries legacy metadata: {Py.Repr(replaced)}");

        // The body is untouched by a metadata replace -- otherwise "the metadata was replaced" could
        // be true of an empty object.
        var body = await S3Fidelity.GetBytes(s3, dst, "migrated/deals.csv");
        Ensure(body.SequenceEqual(Body), $"REPLACE altered the object body: {Py.Repr(body)}");

        // New buckets default to BucketOwnerEnforced, so the owner grant is the only grant there can be.
        var acl = await s3.GetObjectAclAsync(new GetObjectAclRequest { BucketName = dst, Key = "migrated/deals.csv" });
        var grants = acl.Grants ?? [];
        var perms = grants.Select(g => g.Permission?.Value).Order(StringComparer.Ordinal).ToList();
        Ensure(
            perms.SequenceEqual(["FULL_CONTROL"]),
            $"expected the bucket owner to hold exactly FULL_CONTROL on the synced object, got grants {S3Fidelity.Describe(grants)}");
        var ownerIds = grants.Select(g => g.Grantee?.CanonicalUser).ToHashSet();
        Ensure(
            ownerIds.SetEquals([acl.Owner.Id]),
            $"the only grantee must be the bucket owner {Py.Repr(acl.Owner.Id)}, got {Py.Repr(ownerIds.ToList())}");
    }
}
