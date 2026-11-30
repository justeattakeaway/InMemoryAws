// Translated from behavioral/s3/check_list_object_annotations_unissued_continuation_token_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-object-annotations-unissued-continuation-token-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectAnnotationsUnissuedContinuationTokenRejected
{
    private const string Check = "list-object-annotations-unissued-continuation-token-rejected";
    private const string Key = "notes/minutes.txt";
    private const string Forged = "c29tZS1vdGhlci1wYWdl";

    /// <summary>
    /// ListObjectAnnotations pages one annotation at a time through the token it issues, and
    /// refuses a continuation token it never issued, while the issued token still pages.
    /// </summary>
    [Test]
    [DisplayName("s3.list-object-annotations-unissued-continuation-token-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-anntok-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "agenda: budget" });
        foreach (var (name, payload) in new[] { ("attendee", "ops"u8.ToArray()), ("decision", "approved"u8.ToArray()) })
        {
            await S3Fidelity.PutAnnotation(s3, bucket, Key, name, payload);
        }

        var first = await S3Fidelity.ListAnnotations(s3, bucket, Key, max: 1);
        var firstNames = S3Fidelity.AnnotationNames(first);
        Ensure(firstNames.Count == 1, $"a page size of 1 returned {Py.Repr(firstNames)}");
        var token = first.NextContinuationToken;
        Ensure(!string.IsNullOrEmpty(token), "a first page of one of two annotations carried no string continuation token");

        var got = await S3Fidelity.ErrorPair(
            () => s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = Key, MaxAnnotationResults = 1, ContinuationToken = Forged }),
            "expected the call to be refused, but it returned");
        Ensure(got == ("InvalidArgument", "The continuation token provided is incorrect"), $"an unissued continuation token answered {S3Fidelity.Repr(got)}");

        var second = await s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = Key, MaxAnnotationResults = 1, ContinuationToken = token });
        var secondNames = S3Fidelity.AnnotationNames(second);
        var all = firstNames.Concat(secondNames).Order(StringComparer.Ordinal).ToList();
        Ensure(all.SequenceEqual(["attendee", "decision"]), $"the two pages listed {Py.Repr(firstNames)} then {Py.Repr(secondNames)}");
        Ensure(string.IsNullOrEmpty(second.NextContinuationToken), $"the last page still carried a continuation token: {Py.Repr(second.NextContinuationToken)}");
    }
}
