// Translated from behavioral/s3/check_post_object_success_action_status_200_or_unlisted_value_selects_the_empty_reply.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-success-action-status-200-or-unlisted-value-selects-the-empty-reply</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectSuccessActionStatus200OrUnlistedValueSelectsTheEmptyReply
{
    private const string Check = "post-object-success-action-status-200-or-unlisted-value-selects-the-empty-reply";

    /// <summary>success_action_status value sent (null: field absent) -> the status AWS documents for it.</summary>
    private static readonly (string Key, string? Value, int Expected)[] Cases =
    [
        ("inbox/status-200.txt", "200", 200),
        ("inbox/status-absent.txt", null, 204),
        ("inbox/status-unlisted.txt", "299", 204),
    ];

    /// <summary>
    /// A form upload answers 200 with an empty body for success_action_status 200, and 204 when the
    /// field is absent or holds an unlisted value; each upload stores its own file all the same.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/HTTPPOSTForms.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-success-action-status-200-or-unlisted-value-selects-the-empty-reply")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-poststatus-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var url = $"https://{bucket}.s3.{ctx.Region}.amazonaws.com/";
        foreach (var (key, value, expected) in Cases)
        {
            var request = new CreatePresignedPostRequest
            {
                BucketName = bucket,
                Key = key,
                Expires = ctx.Time.GetUtcNow().UtcDateTime.AddSeconds(900),
            };
            if (value is not null)
            {
                request.Fields = new Dictionary<string, string> { ["success_action_status"] = value };
                request.Conditions = [S3PostCondition.ExactMatch("success_action_status", value)];
            }

            var post = await s3.CreatePresignedPostAsync(request);
            var content = Encoding.UTF8.GetBytes($"upload sent with success_action_status={(value ?? "None")}\n");
            var (status, body) = await S3Fidelity.PostForm(ctx, url, [.. post.Fields], "note.txt", content, "text/plain");
            Ensure(
                status == expected && body.Length == 0,
                $"success_action_status={Py.Repr(value)} answered ({status}, {Py.Repr(body.Take(200).ToArray())}), expected ({expected}, b'')");
            var stored = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(stored.AsSpan().SequenceEqual(content), $"{Py.Repr(key)} holds {Py.Repr(stored)}, expected {Py.Repr(content)}");
        }

        var listed = (await S3CoreFidelity.ListAllKeys(s3, bucket, "inbox/")).Order(StringComparer.Ordinal).ToList();
        var want = Cases.Select(c => c.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(listed.SequenceEqual(want), $"the bucket lists {Py.Repr(listed)} after the uploads");
    }
}
