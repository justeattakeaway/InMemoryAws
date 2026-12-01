// Translated from behavioral/s3/check_post_form_fields_before_the_file_over_20_kb_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using System.Xml.Linq;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-form-fields-before-the-file-over-20-kb-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostFormFieldsBeforeTheFileOver20KbRejected
{
    /// <summary>The documented ceiling on a POST form's fields and boundaries, the file's bytes excluded.</summary>
    private const int Limit = 20 * 1024;

    private const string PadField = "x-ignore-padding";
    private static readonly byte[] FileBytes = "payload under a padded form\n"u8.ToArray();

    /// <summary>
    /// A browser POST form whose fields and boundaries before the file reach exactly 20 KB uploads,
    /// while one byte more is refused with 400 and stores nothing.
    /// </summary>
    [Test]
    [DisplayName("s3.post-form-fields-before-the-file-over-20-kb-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-postpad-");
        await S3Fidelity.TagBucket(s3, bucket, "post-form-fields-before-the-file-over-20-kb-rejected");

        const string atKey = "at-limit.txt";
        const string overKey = "over-limit.txt";

        var (url, fields) = await S3Fidelity.PresignedPost(ctx, s3, bucket, atKey);
        var (body, boundary, pre) = Form(fields, Limit);
        var (status, payload) = await Send(ctx, url, body, boundary);
        Ensure(status == 204, $"a form with {pre} pre-file bytes answered {status}: {Py.Repr(payload.Take(300).ToArray())}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, atKey);
        Ensure(stored.SequenceEqual(FileBytes), $"the at-limit upload stored {Py.Repr(stored)}");

        (url, fields) = await S3Fidelity.PresignedPost(ctx, s3, bucket, overKey);
        (body, boundary, pre) = Form(fields, Limit + 1);
        (status, payload) = await Send(ctx, url, body, boundary);
        Ensure(status == 400, $"a form with {pre} pre-file bytes answered {status}: {Py.Repr(payload.Take(300).ToArray())}");
        var error = XElement.Parse(Encoding.UTF8.GetString(payload));
        var code = (string?)error.Element("Code");
        var message = (string?)error.Element("Message");
        Ensure(code == "MalformedPOSTRequest", $"refusal code was {Py.Repr(code)} ({Py.Repr(message)})");
        Ensure(message == "The body of your POST request is not well-formed multipart/form-data.", $"refusal message was {Py.Repr(message)}");

        var missing = await S3Fidelity.HeadError(s3, bucket, overKey, $"HeadObject found {Py.Repr(overKey)}");
        Ensure(missing.Code == "404", $"HeadObject on the refused key answered {Py.Repr(missing.Code)}");
        var listed = (await S3CoreFidelity.ListAllKeys(s3, bucket)).ToHashSet(StringComparer.Ordinal);
        Ensure(listed.SetEquals([atKey]), $"the bucket lists {Py.Repr(listed.Order(StringComparer.Ordinal).ToList())} after the refused upload");
    }

    /// <summary>
    /// <c>_form(fields, pre_file_len)</c>: a multipart body whose bytes before the file content total
    /// exactly <paramref name="preFileLength"/>. The padding goes in an x-ignore- field, which the POST
    /// policy does not have to cover.
    /// </summary>
    private static (byte[] Body, string Boundary, int PreFile) Form(IReadOnlyList<KeyValuePair<string, string>> fields, int preFileLength)
    {
        var boundary = "b" + Guid.NewGuid().ToString("N");
        var ordered = fields.Where(f => f.Key == "key").Concat(fields.Where(f => f.Key != "key"));
        var head = Encoding.UTF8.GetBytes(string.Concat(ordered.Select(f =>
            $"--{boundary}\r\nContent-Disposition: form-data; name=\"{f.Key}\"\r\n\r\n{f.Value}\r\n")));
        var padOpen = Encoding.UTF8.GetBytes($"--{boundary}\r\nContent-Disposition: form-data; name=\"{PadField}\"\r\n\r\n");
        var fileOpen = Encoding.UTF8.GetBytes(
            $"\r\n--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"f.txt\"\r\nContent-Type: text/plain\r\n\r\n");
        var padLength = preFileLength - head.Length - padOpen.Length - fileOpen.Length;
        Ensure(padLength > 0, $"the signed fields alone take {head.Length} bytes; no room to pad");
        byte[] preFile = [.. head, .. padOpen, .. Enumerable.Repeat((byte)'p', padLength), .. fileOpen];
        Ensure(preFile.Length == preFileLength, $"built {preFile.Length} pre-file bytes");
        byte[] body = [.. preFile, .. FileBytes, .. Encoding.UTF8.GetBytes($"\r\n--{boundary}--\r\n")];
        return (body, boundary, preFile.Length);
    }

    /// <summary><c>_send(ctx, url, body, boundary)</c>: POSTs the form and returns (status, body); one 307 is followed.</summary>
    private static async Task<(int Status, byte[] Body)> Send(FidelityContext ctx, string url, byte[] body, string boundary)
    {
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = $"multipart/form-data; boundary={boundary}",
            ["Content-Length"] = body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var (status, answered, payload) = await S3Fidelity.Send(ctx, "POST", url, headers, body);
        if (status == 307 && answered.TryGetValue("location", out var location))
        {
            (status, _, payload) = await S3Fidelity.Send(ctx, "POST", location, headers, body);
        }

        return (status, payload);
    }
}
