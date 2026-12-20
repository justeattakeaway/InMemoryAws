// Translated from behavioral/s3/check_get_object_acl_on_a_missing_bucket_rejected_no_such_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-acl-on-a-missing-bucket-rejected-no-such-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class GetObjectAclOnAMissingBucketRejectedNoSuchBucket
{
    private const string Check = "get-object-acl-on-a-missing-bucket-rejected-no-such-bucket";
    private const string NoBucket = "The specified bucket does not exist";
    private const string NoKey = "The specified key does not exist.";

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex CanonicalId();

    /// <summary>A cleanup running <paramref name="undo"/> where a failed delete raises.</summary>
    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound) => async () =>
    {
        var error = await FidelityContext.CaptureError(undo);
        if (error is not null && !notFound.Contains(error.Code))
        {
            throw error.Exception;
        }
    };

    /// <summary>
    /// <c>_refusal(fn)</c>: the Error block <paramref name="call"/> raises, read raw so its
    /// <c>BucketName</c> member is kept; a success raises instead.
    /// </summary>
    private static async Task<Dictionary<string, string>> Refusal(FidelityContext ctx, Func<Task> call, string bucket, string key)
    {
        await S3Fidelity.Error(call, "expected a refusal, but the call succeeded");
        return await S3Fidelity.RawErrorMembers(ctx, HttpMethod.Get, $"/{bucket}/{Uri.EscapeDataString(key).Replace("%2F", "/", StringComparison.Ordinal)}?acl");
    }

    private static (string?, string?) CodeMessage(Dictionary<string, string> error) =>
        (error.GetValueOrDefault("Code"), error.GetValueOrDefault("Message"));

    private static string Repr(Dictionary<string, string> error) => Py.Repr(error);

    /// <summary>GetObjectAcl on <paramref name="key"/> until the deleted bucket reads as absent, bounded.</summary>
    private static async Task<Dictionary<string, string>> UntilBucketGone(FidelityContext ctx, IAmazonS3 s3, string bucket, string key)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var error = await Refusal(ctx, () => s3.GetObjectAclAsync(new GetObjectAclRequest { BucketName = bucket, Key = key }), bucket, key);
            if (error.GetValueOrDefault("Code") == "NoSuchBucket" || clock.Elapsed > TimeSpan.FromSeconds(60))
            {
                return error;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// GetObjectAcl names a missing bucket with NoSuchBucket, both for a bucket never created and
    /// for one deleted after it held the object, while a live bucket's missing key is NoSuchKey.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-acl-on-a-missing-bucket-rejected-no-such-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-oacl-");
        var never = FidelityContext.UniqueName("sim2real-oacl-absent-");
        const string key = "ledger/entry-0001.txt";

        await S3Fidelity.CreateNamedBucket(ctx, bucket);
        ctx.OnCleanup(Teardown(() => s3.DeleteBucketAsync(bucket), "NoSuchBucket"));
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "entry one" });
        ctx.OnCleanup(Teardown(() => s3.DeleteObjectAsync(bucket, key), "NoSuchBucket"));

        // Positive control: the live object's ACL names the bucket owner with FULL_CONTROL.
        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner.Id;
        Ensure(CanonicalId().IsMatch(owner), $"bucket owner ID is not a 64-hex canonical user ID ({owner.Length} chars)");
        var acl = await s3.GetObjectAclAsync(new GetObjectAclRequest { BucketName = bucket, Key = key });
        Ensure(acl.Owner.Id == owner, $"object ACL owner ID ({(acl.Owner.Id ?? "").Length} chars) is not the bucket owner's");
        var perms = (acl.Grants ?? []).Select(g => (g.Grantee.CanonicalUser == owner, g.Permission?.Value)).ToList();
        Ensure(perms.SequenceEqual([(true, "FULL_CONTROL")]), $"object ACL grants were {Py.Repr(perms)}");

        // Legal neighbour: a live bucket with an absent key answers NoSuchKey, not NoSuchBucket.
        const string absent = "ledger/absent.txt";
        var err = await Refusal(ctx, () => s3.GetObjectAclAsync(new GetObjectAclRequest { BucketName = bucket, Key = absent }), bucket, absent);
        Ensure(CodeMessage(err) == ("NoSuchKey", NoKey), $"absent key in a live bucket gave {Repr(err)}");

        // A bucket name that was never created.
        err = await Refusal(ctx, () => s3.GetObjectAclAsync(new GetObjectAclRequest { BucketName = never, Key = key }), never, key);
        Ensure(CodeMessage(err) == ("NoSuchBucket", NoBucket), $"never-created bucket gave {Repr(err)}");
        Ensure(
            err.GetValueOrDefault("BucketName") == never,
            $"the refusal names bucket {Py.Repr(err.GetValueOrDefault("BucketName"))}, not the requested one");

        // The bucket that held the object, once deleted.
        await s3.DeleteObjectAsync(bucket, key);
        await s3.DeleteBucketAsync(bucket);
        err = await UntilBucketGone(ctx, s3, bucket, key);
        Ensure(CodeMessage(err) == ("NoSuchBucket", NoBucket), $"GetObjectAcl on the deleted bucket gave {Repr(err)}");
        Ensure(
            err.GetValueOrDefault("BucketName") == bucket,
            $"the refusal names bucket {Py.Repr(err.GetValueOrDefault("BucketName"))}, not the deleted one");
        var gone = await S3Fidelity.Error(
            () => s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket }),
            "expected a refusal, but the call succeeded");
        Ensure(
            (gone.Code, gone.Message) == ("NoSuchBucket", NoBucket),
            $"GetBucketAcl on the deleted bucket gave {S3Fidelity.Repr((gone.Code, gone.Message))}");
    }
}
