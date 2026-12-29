// Translated from behavioral/s3/check_version_id_condition_denies_reads_of_one_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.version-id-condition-denies-reads-of-one-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionIdConditionDeniesReadsOfOneVersionRejected
{
    private const string Check = "version-id-condition-denies-reads-of-one-version-rejected";
    private const string Key = "contract.txt";

    /// <summary>
    /// A bucket policy denying s3:GetObjectVersion for one s3:VersionId refuses reads naming that
    /// version; the other version reads by id, and a versionless read serves it once it is latest.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/RetrievingObjectVersions.html
    /// </summary>
    [Test]
    [DisplayName("s3.version-id-condition-denies-reads-of-one-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-vidc-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        var first = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "draft terms" })).VersionId;
        AssertVersionId(first, "the first write");
        var second = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "signed terms" })).VersionId;
        AssertVersionId(second, "the second write");
        Ensure(first != second, "two writes to a versioned key returned the same version id");

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = JsonSerializer.Serialize(new
            {
                Version = "2012-10-17",
                Statement = new[]
                {
                    new
                    {
                        Sid = "HideOneVersion",
                        Effect = "Deny",
                        Principal = new { AWS = ctx.Account },
                        Action = "s3:GetObjectVersion",
                        Resource = $"arn:aws:s3:::{bucket}/{Key}",
                        Condition = new { StringEquals = new Dictionary<string, string> { ["s3:VersionId"] = first } },
                    },
                },
            }),
        });

        // Wait for the new policy to be enforced: two AccessDenied answers in a row.
        await S3PolicyConditions.UntilDenied(
            ctx,
            async _ => $"('served', {Py.Repr(await Read(s3, bucket, first))})",
            (budget, last) => $"the version read was not denied within {budget:F0}s: {last}");

        const string accepted = "the call was accepted where a refusal was expected";
        var want = S3PolicyConditions.ExplicitDeny(ctx, "s3:GetObjectVersion", bucket, Key);
        var got = await S3Fidelity.ErrorPair(() => Read(s3, bucket, first), accepted);
        Ensure(got == want, $"reading the denied version answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        var other = await Read(s3, bucket, second);
        Ensure(other.AsSpan().SequenceEqual("signed terms"u8), $"the version the policy does not name read as {Py.Repr(other)}");
        var latest = await Read(s3, bucket);
        Ensure(latest.AsSpan().SequenceEqual("signed terms"u8), $"a versionless read returned {Py.Repr(latest)}");

        await s3.DeleteObjectAsync(bucket, Key, second);
        var current = await Read(s3, bucket);
        Ensure(current.AsSpan().SequenceEqual("draft terms"u8), $"with the newer version removed, a versionless read returned {Py.Repr(current)}");
        got = await S3Fidelity.ErrorPair(() => Read(s3, bucket, first), accepted);
        Ensure(got == want, $"the same version addressed by id answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
    }

    /// <summary>A write to a versioning-enabled bucket returns a real version id, never the null version.</summary>
    private static void AssertVersionId(string? value, string what) =>
        Ensure(
            value is { Length: > 0 and <= 1024 } and not "null",
            $"{what} to a versioning-enabled bucket returned version id {Py.Repr(value)}");

    private static async Task<byte[]> Read(AmazonS3Client s3, string bucket, string? versionId = null)
    {
        using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = versionId });
        return await S3Fidelity.ReadBody(response);
    }
}
