// Translated from behavioral/s3/check_put_object_tagging_duplicate_key_on_a_noncurrent_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-tagging-duplicate-key-on-a-noncurrent-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectTaggingDuplicateKeyOnANoncurrentVersionRejected
{
    private const string Check = "put-object-tagging-duplicate-key-on-a-noncurrent-version-rejected";
    private const string Key = "reports/q3.json";
    private static readonly (string? Code, string? Message) SameKeyTwice = ("InvalidTag", "Cannot provide multiple Tags with the same key");

    /// <summary>
    /// Tag keys on an object version are unique and case-sensitive: keys differing only in case
    /// are kept apart, a repeated key is refused InvalidTag and leaves every version's tags as they were.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-tagging-duplicate-key-on-a-noncurrent-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-tagdupver-");
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");

        var older = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "{\"rev\": 1}" })).VersionId;
        var newer = (await S3Fidelity.PutWithInlineTags(s3, bucket, Key, "{\"rev\": 2}"u8.ToArray(), ("team", "finance"))).VersionId;
        Ensure(older != newer, $"two writes to a versioned key returned one version id ({Py.Repr(older)})");

        // Legal neighbour: keys that differ only in letter case are distinct keys.
        await PutTags(s3, bucket, older, ("Stage", "archived"), ("stage", "draft"));
        var caseVariants = new Dictionary<string, object?> { ["Stage"] = "archived", ["stage"] = "draft" };
        Ensure(Py.Equal(await TagsOf(s3, bucket, older), caseVariants), $"the older version's case-variant tags read back as {Py.Repr(await TagsOf(s3, bucket, older))}");

        (string, string)[] repeated = [("Stage", "archived"), ("owner", "ops"), ("owner", "ops")];
        var got = await S3Fidelity.ErrorPair(() => PutTags(s3, bucket, older, repeated), "the tag set with a repeated key was accepted");
        Ensure(got == SameKeyTwice, $"an identical repeated tag key was refused as {S3Fidelity.Repr(got)}");

        // Nothing of the refused set landed on either version.
        Ensure(Py.Equal(await TagsOf(s3, bucket, older), caseVariants), $"after the refusal the older version's tags are {Py.Repr(await TagsOf(s3, bucket, older))}");
        var finance = new Dictionary<string, object?> { ["team"] = "finance" };
        Ensure(Py.Equal(await TagsOf(s3, bucket, newer), finance), $"after the refusal the current version's tags are {Py.Repr(await TagsOf(s3, bucket, newer))}");

        // The same set without the repeat is accepted and replaces the older version's tags.
        var answered = await PutTags(s3, bucket, older, repeated[..2]);
        Ensure(answered.VersionId == older, $"PutObjectTagging answered version {Py.Repr(answered.VersionId)}, not the one it tagged");
        Ensure(
            Py.Equal(await TagsOf(s3, bucket, older), new Dictionary<string, object?> { ["Stage"] = "archived", ["owner"] = "ops" }),
            $"the corrected set read back as {Py.Repr(await TagsOf(s3, bucket, older))}");
        Ensure(Py.Equal(await TagsOf(s3, bucket, newer), finance), $"tagging the older version changed the current one to {Py.Repr(await TagsOf(s3, bucket, newer))}");
    }

    /// <summary><c>s3.put_object_tagging(Bucket=bucket, Key=_KEY, VersionId=version, Tagging={"TagSet": [...]})</c>.</summary>
    private static Task<PutObjectTaggingResponse> PutTags(IAmazonS3 s3, string bucket, string version, params (string Key, string Value)[] tags) =>
        s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = version,
            Tagging = new Tagging { TagSet = [.. tags.Select(t => new Tag { Key = t.Key, Value = t.Value })] },
        });

    /// <summary><c>_tags_of(s3, bucket, version)</c>.</summary>
    private static async Task<Dictionary<string, object?>> TagsOf(IAmazonS3 s3, string bucket, string version) =>
        S3Fidelity.TagSetAsMap(await S3Fidelity.ReadObjectTagSet(s3, bucket, Key, version));
}
