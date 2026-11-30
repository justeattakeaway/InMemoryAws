// Translated from behavioral/s3/check_post_object_requires_valid_policy_signature.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-requires-valid-policy-signature</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectRequiresValidPolicySignature
{
    private const string Check = "post-object-requires-valid-policy-signature";
    private const string ObjectKey = "inbox/form-upload.txt";
    private const string NoSuchKeyMessage = "The specified key does not exist.";

    private const string SigMismatch =
        "The request signature we calculated does not match the signature you provided. " +
        "Check your key and signing method.";

    private static readonly byte[] ObjectBody = "bytes a browser form tried to POST straight to S3"u8.ToArray();

    /// <summary>
    /// A browser POST Object to a private bucket with NO policy/signature, and one with a FORGED
    /// x-amz-signature, are each refused and store nothing; a correctly-signed POST policy stores it.
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-requires-valid-policy-signature")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-behav-postsig-", Check);
        var postUrl = await S3Fidelity.BucketPostUrl(ctx, s3, bucket);

        // NEGATIVE (a): a multipart POST carrying only the key, no policy and no signature.
        var (status, body) = await S3Fidelity.PostForm(ctx, postUrl, [new("key", ObjectKey)], ObjectKey, ObjectBody);

        // An anonymous form to a private bucket is an unauthenticated write, refused as such.
        AssertRefused("with no policy/signature", status, body, ("AccessDenied", "Access Denied"));
        await AssertAbsent(s3, bucket, ObjectKey);

        // NEGATIVE (b): a correctly-built POST policy whose signature hex is then zeroed out.
        var (_, signed) = await S3Fidelity.PresignedPost(ctx, s3, bucket, ObjectKey);
        var forged = signed.Select(f => f.Key == "x-amz-signature" ? new KeyValuePair<string, string>(f.Key, new string('0', f.Value.Length)) : f).ToList();
        Ensure(forged.Any(f => f.Key == "x-amz-signature"), "the signed form carries no x-amz-signature field");
        (status, body) = await S3Fidelity.PostForm(ctx, postUrl, forged, ObjectKey, ObjectBody);
        AssertRefused("with a forged x-amz-signature", status, body, ("SignatureDoesNotMatch", SigMismatch));
        await AssertAbsent(s3, bucket, ObjectKey);

        // POSITIVE CONTROL: the untampered signed form stores the object and HeadObject finds it.
        (status, body) = await S3Fidelity.PostForm(ctx, postUrl, signed, ObjectKey, ObjectBody);
        Ensure(status == 204, $"the correctly-signed POST policy answered {status} {Py.Repr(S3Fidelity.XmlCodeMessage(body).Code)}, expected 204");
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = ObjectKey });
        Ensure(head.ContentLength == ObjectBody.Length, $"HeadObject reports ContentLength {head.ContentLength}, expected {ObjectBody.Length}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, ObjectKey);
        Ensure(stored.SequenceEqual(ObjectBody), $"the signed POST stored {Py.Repr(stored)}, expected {Py.Repr(ObjectBody)}");
    }

    /// <summary><c>_assert_refused(label, status, body, expected)</c>: the POST answered 403 with exactly the expected S3 error.</summary>
    private static void AssertRefused(string label, int status, byte[] body, (string, string) expected)
    {
        var got = S3Fidelity.XmlCodeMessage(body);
        Ensure(
            status == 403 && got == expected,
            $"the POST form {label} answered {status} {S3Fidelity.Repr(got)}, expected 403 {S3Fidelity.Repr(expected)}");
    }

    /// <summary><c>_absent(s3, bucket, key)</c>: the owner's GetObject reports the key absent with NoSuchKey.</summary>
    private static async Task AssertAbsent(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => S3Fidelity.GetBytes(s3, bucket, key))
            ?? throw Fail($"GetObject found {Py.Repr(key)}; an unsigned/forged POST must store nothing");
        Ensure(
            (error.Code, error.Message) == ("NoSuchKey", NoSuchKeyMessage),
            $"GetObject on {Py.Repr(key)} failed with {Py.Repr(error.Code)} {Py.Repr(error.Message)}; expected " +
            $"NoSuchKey {Py.Repr(NoSuchKeyMessage)}");
    }
}
