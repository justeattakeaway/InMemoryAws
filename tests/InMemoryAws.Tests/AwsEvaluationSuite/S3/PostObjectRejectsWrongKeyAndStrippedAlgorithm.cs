// Translated from behavioral/s3/check_post_object_rejects_wrong_key_and_stripped_algorithm.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-rejects-wrong-key-and-stripped-algorithm</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectRejectsWrongKeyAndStrippedAlgorithm
{
    private const string Check = "post-object-rejects-wrong-key-and-stripped-algorithm";
    private const string ObjectKey = "inbox/form-upload.txt";

    // AWS's published example access key id (from its documentation); it belongs to no account.
    private const string UnknownAccessKey = "AKIAIOSFODNN7EXAMPLE";
    private const string NoSuchKeyMessage = "The specified key does not exist.";
    private const string UnknownKeyMessage = "The AWS Access Key Id you provided does not exist in our records.";
    private const string NoAlgorithmMessage =
        "Bucket POST must contain a field named 'X-Amz-Algorithm'.  If it is specified, please "
        + "check the order of the fields.";

    private static readonly byte[] ObjectBody = "bytes a malformed browser form tried to POST"u8.ToArray();

    /// <summary>
    /// POST Object forms naming an access key that exists in no account, or missing the
    /// x-amz-algorithm field, are each refused and store nothing; the valid form stores the object.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sigv4-UsingHTTPPOST.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-rejects-wrong-key-and-stripped-algorithm")]
    [KnownFidelityGap(FidelityGap.Other, "an access key the cloud doesn't know is served, not refused InvalidAccessKeyId, so tests can sign with any credentials (InMemoryAwsCloud.SecretAccessKeys)")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-postkey-");
        var postUrl = await S3Fidelity.BucketPostUrl(ctx, s3, bucket);

        // Presign with SigV4 so the form carries the x-amz-* fields the negatives tamper with.
        var (_, signed) = await S3Fidelity.PresignedPost(ctx, s3, bucket, ObjectKey);

        // NEGATIVE 1: the x-amz-credential names AWS's documentation example key, which no account owns.
        var credential = signed.FirstOrDefault(f => f.Key == "x-amz-credential").Value
            ?? throw Fail("the signed form carries no x-amz-credential field");
        var scope = credential[(credential.IndexOf('/', StringComparison.Ordinal) + 1)..];
        var wrongKey = signed.Select(f => f.Key == "x-amz-credential" ? new KeyValuePair<string, string>(f.Key, $"{UnknownAccessKey}/{scope}") : f).ToList();
        await Refused(ctx, postUrl, wrongKey, 403, "InvalidAccessKeyId", UnknownKeyMessage, "naming an unknown access key");
        await Absent(s3, bucket, ObjectKey);

        // NEGATIVE 2: the x-amz-algorithm field the policy was signed under is stripped out.
        var noAlgorithm = signed.Where(f => f.Key != "x-amz-algorithm").ToList();
        await Refused(ctx, postUrl, noAlgorithm, 400, "InvalidArgument", NoAlgorithmMessage, "missing x-amz-algorithm");
        await Absent(s3, bucket, ObjectKey);

        // POSITIVE CONTROL: the untampered form stores the object.
        var (status, body) = await S3Fidelity.PostForm(ctx, postUrl, signed, ObjectKey, ObjectBody);
        Ensure(
            status == 204,
            $"the correctly-signed POST policy answered {status} {Py.Repr(S3Fidelity.XmlCodeMessage(body).Code)}, expected 204");
        var stored = await S3Fidelity.GetBytes(s3, bucket, ObjectKey);
        Ensure(stored.SequenceEqual(ObjectBody), $"the valid POST stored {Py.Repr(stored)}, expected {Py.Repr(ObjectBody)}");
    }

    /// <summary><c>_refused(ctx, url, key, fields, want_status, code, message, label)</c>: the POST form is refused with exactly this S3 error.</summary>
    private static async Task Refused(FidelityContext ctx, string url, List<KeyValuePair<string, string>> fields, int wantStatus, string code, string message, string label)
    {
        var (status, body) = await S3Fidelity.PostForm(ctx, url, fields, ObjectKey, ObjectBody);
        var (gotCode, gotMessage) = S3Fidelity.XmlCodeMessage(body);
        Ensure(
            (status, gotCode, gotMessage) == (wantStatus, code, message),
            $"the POST form {label} answered {status} {Py.Repr(gotCode)} {Py.Repr(gotMessage)}, expected " +
            $"{wantStatus} {Py.Repr(code)} {Py.Repr(message)}");
    }

    /// <summary><c>_absent(s3, bucket, key)</c>: the owner's GetObject reports the key absent with NoSuchKey.</summary>
    private static async Task Absent(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => S3Fidelity.GetBytes(s3, bucket, key))
            ?? throw Fail($"GetObject found {Py.Repr(key)}; a refused POST must store nothing");
        Ensure(
            (error.Code, error.Message) == ("NoSuchKey", NoSuchKeyMessage),
            $"GetObject on {Py.Repr(key)} failed with {Py.Repr(error.Code)} {Py.Repr(error.Message)}; expected " +
            $"NoSuchKey {Py.Repr(NoSuchKeyMessage)}");
    }
}
