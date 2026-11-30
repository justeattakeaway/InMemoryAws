// Translated from behavioral/s3/check_s3_lcp_expiration_header_follows_tag_and_size_filters.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-expiration-header-follows-tag-and-size-filters</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpExpirationHeaderFollowsTagAndSizeFilters
{
    /// <summary>
    /// Tag and size lifecycle filters decide which objects get x-amz-expiration: a tagged and a
    /// 200-byte object get their rule's expiry, an untagged 1-byte object gets none, and tagging it
    /// afterward makes HeadObject name the tag rule.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-expiration-header-follows-tag-and-size-filters")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);
        await S3Fidelity.PutLifecycle(
            s3,
            bucket,
            new LifecycleRule
            {
                Id = "tagged",
                Status = LifecycleRuleStatus.Enabled,
                Filter = new LifecycleFilter { Tag = S3Fidelity.LifecycleTag("tier", "scratch") },
                Expiration = new LifecycleRuleExpiration { Days = 2 },
            },
            new LifecycleRule
            {
                Id = "big",
                Status = LifecycleRuleStatus.Enabled,
                Filter = new LifecycleFilter { ObjectSizeGreaterThan = 100 },
                Expiration = new LifecycleRuleExpiration { Days = 5 },
            });
        await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["tagged", "big"]), $"the tag+size configuration on {bucket}");

        // Barrier: wait until the size rule stamps a fresh 200-byte object, so the evaluator holds this
        // configuration before the absence on x/plain can mean anything.
        var big = new byte[200];
        Array.Fill(big, (byte)'z');
        await S3LcpFidelity.AwaitStamp(s3, bucket, "barrier/", big);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "x/plain", ContentBody = "x" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "x/tagged", ContentBody = "x", TagSet = [new Tag { Key = "tier", Value = "scratch" }] });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "x/big", InputStream = new MemoryStream(big) });

        async Task<(DateTime LastModified, string? Header, (DateTime When, string Rule)? Got)> Stamp(string key)
        {
            var head = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
            return (head.LastModified, head.Expiration, S3Fidelity.ExpirationStamp(head.Expiration));
        }

        var (lastModified, _, got) = await Stamp("x/tagged");
        Ensure(got == (S3Fidelity.MidnightAfter(lastModified, 2), "tagged"), $"the tagged object expires {S3Fidelity.ReprStamp(got)}; the tag rule (2 days) matches it");
        (lastModified, _, got) = await Stamp("x/big");
        Ensure(got == (S3Fidelity.MidnightAfter(lastModified, 5), "big"), $"the 200-byte object expires {S3Fidelity.ReprStamp(got)}; the ObjectSizeGreaterThan=100 rule (5 days) matches it");
        (_, var header, got) = await Stamp("x/plain");
        Ensure(got is null, $"the untagged 1-byte object carries x-amz-expiration {Py.Repr(header)}; no rule matches it");

        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest { BucketName = bucket, Key = "x/plain", Tagging = new Tagging { TagSet = [new Tag { Key = "tier", Value = "scratch" }] } });
        (lastModified, _, got) = await Stamp("x/plain");
        Ensure(got == (S3Fidelity.MidnightAfter(lastModified, 2), "tagged"), $"after tagging, x/plain expires {S3Fidelity.ReprStamp(got)}; the tag rule now matches it");
    }
}
