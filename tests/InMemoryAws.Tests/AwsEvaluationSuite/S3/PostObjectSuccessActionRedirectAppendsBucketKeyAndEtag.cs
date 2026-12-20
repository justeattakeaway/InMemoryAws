// Translated from behavioral/s3/check_post_object_success_action_redirect_appends_bucket_key_and_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-success-action-redirect-appends-bucket-key-and-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectSuccessActionRedirectAppendsBucketKeyAndEtag
{
    private const string Check = "post-object-success-action-redirect-appends-bucket-key-and-etag";
    private const string Landing = "https://example.com/upload-done";
    private const string Key = "receipts/form-entry-31.txt";
    private static readonly byte[] Content = "form receipt thirty-one: two lines of text\nsecond line\n"u8.ToArray();

    /// <summary>
    /// A form upload naming success_action_redirect answers 303 to that URL with the bucket, key and
    /// the stored object's ETag appended, so a browser lands on a page that knows what it uploaded.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/HTTPPOSTForms.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-success-action-redirect-appends-bucket-key-and-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-postredir-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var post = await s3.CreatePresignedPostAsync(new CreatePresignedPostRequest
        {
            BucketName = bucket,
            Key = Key,
            Fields = new Dictionary<string, string> { ["success_action_redirect"] = Landing },
            Conditions = [S3PostCondition.ExactMatch("success_action_redirect", Landing)],
            Expires = ctx.Time.GetUtcNow().UtcDateTime.AddSeconds(900),
        });
        var (status, headers, body) = await S3Fidelity.PostFormAnswer(
            ctx, $"https://{bucket}.s3.{ctx.Region}.amazonaws.com/", [.. post.Fields], "entry.txt", Content, "text/plain");
        Ensure(status == 303, $"the form upload answered {status}, expected 303: {Py.Repr(body.Take(300).ToArray())}");
        var location = headers.GetValueOrDefault("location");
        Ensure(!string.IsNullOrEmpty(location), $"the 303 carried no Location header; headers were {Py.Repr(headers)}");
        var target = new Uri(location);
        var landing = new Uri(Landing);
        Ensure(
            (target.Scheme, target.Authority, target.AbsolutePath) == (landing.Scheme, landing.Authority, landing.AbsolutePath),
            $"the redirect went to {Py.Repr(location)}, not to the form's {Py.Repr(Landing)}");
        var query = ParseQs(target.Query);
        var expectedEtag = "\"" + Convert.ToHexStringLower(MD5.HashData(Content)) + "\"";
        var want = new Dictionary<string, List<string>>(StringComparer.Ordinal)
        {
            ["bucket"] = [bucket],
            ["key"] = [Key],
            ["etag"] = [expectedEtag],
        };
        Ensure(
            Py.Equal(query, want),
            $"the redirect query was {Py.Repr(query)}, expected bucket={Py.Repr(bucket)}, key={Py.Repr(Key)}, etag={Py.Repr(expectedEtag)}");
        var head = await s3.GetObjectMetadataAsync(bucket, Key);
        Ensure(head.ETag == expectedEtag, $"HeadObject reports ETag {Py.Repr(head.ETag)}; the redirect named {Py.Repr(expectedEtag)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(stored.AsSpan().SequenceEqual(Content), $"the stored object holds {Py.Repr(stored)}, expected {Py.Repr(Content)}");
    }

    /// <summary><c>urllib.parse.parse_qs(query, strict_parsing=True)</c>.</summary>
    private static Dictionary<string, List<string>> ParseQs(string query)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var pair in query.TrimStart('?').Split('&'))
        {
            var at = pair.IndexOf('=', StringComparison.Ordinal);
            Ensure(at > 0, $"bad query field: {Py.Repr(pair)}");
            var name = Uri.UnescapeDataString(pair[..at].Replace('+', ' '));
            var value = Uri.UnescapeDataString(pair[(at + 1)..].Replace('+', ' '));
            if (value.Length == 0)
            {
                continue;
            }

            if (!result.TryGetValue(name, out var values))
            {
                result[name] = values = [];
            }

            values.Add(value);
        }

        return result;
    }
}
