// Translated from behavioral/s3/check_directory_bucket_object_annotations_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-object-annotations-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketObjectAnnotationsRejected
{
    private const string Check = "directory-bucket-object-annotations-rejected";

    private const string Key = "ledger/2026/entry.json";

    private const string Name = "review-state";

    private static readonly (string?, int, string?) NotSupported = ("NotImplemented", 501, "This bucket does not support Object Annotation.");

    private static readonly byte[] Payload = "{\"reviewer\":\"a\",\"state\":\"approved\"}"u8.ToArray();

    /// <summary>
    /// Every object-annotation call on a directory bucket answers 501 NotImplemented with its exact
    /// message and the object stays intact, while the same annotation lands on a general-purpose bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-object-annotations-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var controlPlane = ctx.S3Control;

        var plain = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-annot-gp-");
        var directory = await DirectoryBucketLoggingCallsRejected.DirectoryBucket(ctx, "sim2real-behav-annot-dir-", Check);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(s3, directory));

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = plain, Key = Key, ContentBody = "ledger-body" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = Key, ContentBody = "ledger-body" });

        // Positive control: the identical annotation on a general-purpose bucket is stored and read back.
        await S3Fidelity.PutAnnotation(s3, plain, Key, Name, Payload);
        var got = await S3Fidelity.AnnotationPayload(s3, plain, Key, Name);
        Ensure(got.SequenceEqual(Payload), $"the general-purpose annotation read back {Py.Repr(got)}, expected {Py.Repr(Payload)}");

        var put = await S3Fidelity.ErrorWithStatus(() => S3Fidelity.PutAnnotation(s3, directory, Key, Name, Payload), "the call was expected to be refused but returned a success");
        Ensure(put == NotSupported, $"PutObjectAnnotation on a directory bucket gave {S3Fidelity.Repr(put)}");

        var read = await S3Fidelity.ErrorWithStatus(() => S3Fidelity.GetAnnotation(s3, directory, Key, Name), "the call was expected to be refused but returned a success");
        Ensure(read == NotSupported, $"GetObjectAnnotation on a directory bucket gave {S3Fidelity.Repr(read)}");

        var listed = await S3Fidelity.ErrorWithStatus(() => S3Fidelity.ListAnnotations(s3, directory, Key), "the call was expected to be refused but returned a success");
        Ensure(listed == NotSupported, $"ListObjectAnnotations on a directory bucket gave {S3Fidelity.Repr(listed)}");

        var dropped = await S3Fidelity.ErrorWithStatus(
            () => s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest { BucketName = directory, Key = Key, AnnotationName = Name }),
            "the call was expected to be refused but returned a success");
        Ensure(dropped == NotSupported, $"DeleteObjectAnnotation on a directory bucket gave {S3Fidelity.Repr(dropped)}");

        var body = await S3Fidelity.GetBytes(s3, directory, Key);
        Ensure(body.SequenceEqual("ledger-body"u8.ToArray()), $"the directory-bucket object read back {Py.Repr(body)} after the refusals");

        var names = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, plain, Key));
        Ensure(names.SequenceEqual([Name]), $"the general-purpose object lists annotations {Py.Repr(names)}, expected [{Py.Repr(Name)}]");
    }
}
