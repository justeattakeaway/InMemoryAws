// Translated from behavioral/s3/check_post_object_without_x_amz_date_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-without-x-amz-date-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectWithoutXAmzDateRejected
{
    private const string Check = "post-object-without-x-amz-date-rejected";
    private const double PaceSeconds = 2;
    private const string Prefix = "forms/";

    private const string NoDate =
        "Bucket POST must contain a field named 'X-Amz-Date'.  If it is specified, please check "
        + "the order of the fields.";

    // (variant, x-amz-date in the policy conditions, x-amz-date in the form, expected)
    private static readonly (string Variant, bool DateInPolicy, bool DateInForm, (int Status, (string?, string?)? Error) Expected)[] Variants =
    [
        ("with-date", true, true, (201, null)),
        ("no-date-anywhere", false, false, (400, ("InvalidArgument", NoDate))),
        ("date-only-in-policy", true, false, (400, ("InvalidArgument", NoDate))),
        ("with-date-again", true, true, (201, null)),
    ];

    /// <summary>
    /// A SigV4 POST Object form must carry x-amz-date: one signed without it anywhere, or with it in
    /// the policy but not the form, is refused and stores nothing, while the same form with the field
    /// is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sigv4-HTTPPOSTConstructPolicy.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-without-x-amz-date-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-postdate-");
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceSeconds));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        var target = await S3Fidelity.BucketPostUrl(ctx, s3, bucket);

        var observed = new Dictionary<string, (int Status, (string?, string?)? Error)>(StringComparer.Ordinal);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (variant, dateInPolicy, dateInForm, _) in Variants)
        {
            var key = $"{Prefix}{variant}-{$"{Guid.NewGuid():N}"[..12]}.txt";
            keys[variant] = key;
            var form = Form(ctx, bucket, key, dateInPolicy, dateInForm);
            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceSeconds)); // pacing between mutating calls
            var (status, body) = await S3Fidelity.PostForm(ctx, target, form, "f.txt", Encoding.UTF8.GetBytes($"body of {variant}"), "text/plain");
            observed[variant] = (status, ErrorOf(body));
        }

        foreach (var (variant, _, _, want) in Variants)
        {
            Ensure(
                observed[variant] == want,
                $"variant {variant}: expected {Repr(want)}, got {Repr(observed[variant])}; " +
                $"every variant: {{{string.Join(", ", observed.Select(o => $"{Py.Repr(o.Key)}: {Repr(o.Value)}"))}}}");
        }

        // Only the accepted forms stored their object; a refused form left no key behind.
        var stored = (await S3CoreFidelity.ListAllKeys(s3, bucket, Prefix)).ToHashSet(StringComparer.Ordinal);
        var accepted = Variants.Where(v => v.Expected.Status == 201).Select(v => keys[v.Variant]).ToHashSet(StringComparer.Ordinal);
        Ensure(
            stored.SetEquals(accepted),
            $"the bucket must hold exactly the accepted keys {Py.Repr(accepted.Order(StringComparer.Ordinal).ToList())}, " +
            $"it lists {Py.Repr(stored.Order(StringComparer.Ordinal).ToList())}");
        foreach (var variant in new[] { "with-date", "with-date-again" })
        {
            var got = await S3Fidelity.GetBytes(s3, bucket, keys[variant]);
            Ensure(got.SequenceEqual(Encoding.UTF8.GetBytes($"body of {variant}")), $"{variant}: stored body {Py.Repr(got)}");
        }
    }

    /// <summary><c>_error_of(body)</c>: (Code, Message) of an S3 XML error document, or null for a body that is not one.</summary>
    private static (string?, string?)? ErrorOf(byte[] body)
    {
        XElement root;
        try
        {
            root = XElement.Parse(Encoding.UTF8.GetString(body));
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        if (root.Name.LocalName != "Error" || root.Name.NamespaceName.Length > 0)
        {
            return null;
        }

        return (root.Element("Code")?.Value, root.Element("Message")?.Value);
    }

    /// <summary>
    /// <c>_form(region, bucket, key, ...)</c>: the fields of a SigV4-signed POST policy form (all but
    /// <c>file</c>), signed with the run's own key pair on the check's clock.
    /// </summary>
    private static List<KeyValuePair<string, string>> Form(FidelityContext ctx, string bucket, string key, bool dateInPolicy, bool dateInForm)
    {
        var now = ctx.Time.GetUtcNow().UtcDateTime;
        var amzDate = S3Fidelity.AmzDate(now);
        var day = amzDate[..8];
        var credential = $"{S3Fidelity.AccessKey}/{day}/{ctx.Region}/s3/aws4_request";
        var conditions = new JsonArray(
            new JsonObject { ["bucket"] = bucket },
            new JsonObject { ["key"] = key },
            new JsonObject { ["x-amz-algorithm"] = "AWS4-HMAC-SHA256" },
            new JsonObject { ["x-amz-credential"] = credential },
            new JsonObject { ["success_action_status"] = "201" });
        if (dateInPolicy)
        {
            conditions.Add(new JsonObject { ["x-amz-date"] = amzDate });
        }

        var expiry = S3Fidelity.IsoSeconds(now.AddMinutes(15));
        var policy = Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonObject { ["expiration"] = expiry, ["conditions"] = conditions }.ToJsonString()));
        List<KeyValuePair<string, string>> fields =
        [
            new("key", key),
            new("x-amz-algorithm", "AWS4-HMAC-SHA256"),
            new("x-amz-credential", credential),
            new("success_action_status", "201"),
            new("policy", policy),
            new("x-amz-signature", S3Fidelity.HmacHex(S3Fidelity.SigningKey(S3Fidelity.SecretKey, day, ctx.Region), policy)),
        ];
        if (dateInForm)
        {
            fields.Add(new("x-amz-date", amzDate));
        }

        return fields;
    }

    private static string Repr((int Status, (string?, string?)? Error) value) =>
        $"({value.Status}, {(value.Error is { } error ? S3Fidelity.Repr(error) : "None")})";
}
