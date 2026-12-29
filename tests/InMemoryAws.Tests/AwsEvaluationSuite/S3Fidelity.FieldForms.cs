using System.Text;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the checks that grade one extra field of a browser POST upload share.</summary>
public static class S3FieldForms
{
    /// <summary>
    /// <c>form(key, extra, payload)</c>: signs a POST policy that permits exactly the
    /// <paramref name="extra"/> fields, then POSTs them, <c>key</c> and the policy fields (in
    /// <c>generate_presigned_post</c>'s order) with <paramref name="payload"/> as the trailing file part.
    /// </summary>
    public static async Task<(int Status, byte[] Body)> Submit(
        FidelityContext ctx,
        IAmazonS3 s3,
        string bucket,
        string key,
        IReadOnlyList<(string Name, string Value)> extra,
        byte[] payload,
        string boundary,
        string fileName = "blob.bin")
    {
        ArgumentNullException.ThrowIfNull(extra);
        ArgumentNullException.ThrowIfNull(payload);
        var (url, signed) = await S3Fidelity.PresignedPost(
            ctx, s3, bucket, key, 600, [.. extra.Select(f => S3PostCondition.ExactMatch(f.Name, f.Value))]);
        var fields = extra.Concat(signed.Where(f => extra.All(e => e.Name != f.Key)).Select(f => (Name: f.Key, f.Value)));

        using var body = new MemoryStream();
        foreach (var (name, value) in fields)
        {
            body.Write(Encoding.UTF8.GetBytes($"--{boundary}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n{value}\r\n"));
        }

        body.Write(Encoding.UTF8.GetBytes(
            $"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{fileName}\"\r\nContent-Type: application/octet-stream\r\n\r\n"));
        body.Write(payload);
        body.Write(Encoding.UTF8.GetBytes($"\r\n--{boundary}--\r\n"));
        var headers = new Dictionary<string, string> { ["Content-Type"] = $"multipart/form-data; boundary={boundary}" };
        var (status, _, answer) = await S3Fidelity.Send(ctx, "POST", url, headers, body.ToArray());
        return (status, answer);
    }

    /// <summary><c>_refusal(lambda: s3.get_object(Bucket=bucket, Key=key))</c>.</summary>
    public static Task<(string? Code, string? Message)> ReadRefusal(IAmazonS3 s3, string bucket, string key)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return S3Fidelity.ClientError(() => s3.GetObjectAsync(bucket, key), "expected a refusal, but the call returned an object");
    }
}
