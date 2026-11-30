// Translated from behavioral/s3/check_post_object_with_valid_policy_stores_the_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-with-valid-policy-stores-the-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectWithValidPolicyStoresTheObject
{
    private const string Check = "post-object-with-valid-policy-stores-the-object";
    private const string ObjectKey = "inbox/form-upload.txt";
    private static readonly byte[] ObjectBody = "bytes a browser form posted under a correctly-signed policy"u8.ToArray();

    /// <summary>
    /// A browser multipart POST Object sent with a correctly-signed POST policy answers 204 and the bucket
    /// then holds exactly that one key with the posted bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-with-valid-policy-stores-the-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-behav-postok-", Check);

        // Presign with SigV4 explicitly, so the form does not depend on the SDK's default signer.
        var (_, fields) = await S3Fidelity.PresignedPost(ctx, s3, bucket, ObjectKey);
        var url = await S3Fidelity.BucketPostUrl(ctx, s3, bucket);

        // One 307 is followed, as any client does (PostForm follows it).
        var (status, body) = await S3Fidelity.PostForm(ctx, url, fields, ObjectKey, ObjectBody);
        Ensure(status == 204, $"the signed POST policy answered {status} {Py.Repr(S3Fidelity.XmlCodeMessage(body).Code)}, expected 204");
        var stored = await S3Fidelity.GetBytes(s3, bucket, ObjectKey);
        Ensure(stored.SequenceEqual(ObjectBody), $"the POST stored {Py.Repr(stored)}, expected {Py.Repr(ObjectBody)}");
        var keys = (await S3CoreFidelity.ListAllKeys(s3, bucket)).ToHashSet();
        Ensure(
            keys.SetEquals([ObjectKey]),
            $"the POST left the bucket holding {Py.Repr(keys.Order(StringComparer.Ordinal).ToList())}, expected only the signed key");
    }
}
