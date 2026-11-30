// Translated from behavioral/s3/check_list_objects_url_encoding_type_encodes_keys_prefixes_and_markers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Listing;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-objects-url-encoding-type-encodes-keys-prefixes-and-markers</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectsUrlEncodingTypeEncodesKeysPrefixesAndMarkers
{
    /// <summary>Keys carrying a space, a plus, an ampersand and a non-ASCII letter, two of them under a prefix.</summary>
    private static readonly string[] Keys = ["café/menu.txt", "dir one/a b.txt", "dir one/c+d.txt", "plain.txt", "top&level.txt"];

    /// <summary>
    /// ListObjects with EncodingType=url form-encodes every key, common prefix, marker and NextMarker
    /// it returns (a space as '+', a '+' as %2B), and an unencoded Marker resumes after that prefix.
    /// </summary>
    [Test]
    [DisplayName("s3.list-objects-url-encoding-type-encodes-keys-prefixes-and-markers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lsenc-");
        await S3Fidelity.TagBucket(s3, bucket, "list-objects-url-encoding-type-encodes-keys-prefixes-and-markers");
        foreach (var key in Keys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "x" });
        }

        // The .NET SDK decodes a url-encoded listing it asked for; botocore leaves it as S3 wrote it,
        // so each page is read off the wire.
        var whole = await Get(ctx, bucket, "encoding-type=url");
        Ensure(whole.Member("EncodingType") == "url", $"the response echoed EncodingType {Py.Repr(whole.Member("EncodingType"))}");
        var got = whole.Keys();
        Ensure(got.SequenceEqual(Keys.Select(Encoded)), $"the url-encoded keys were {Py.Repr(got)}");

        var first = await Get(ctx, bucket, "encoding-type=url&delimiter=%2F&max-keys=2");
        var prefixes = first.Prefixes();
        Ensure(prefixes.SequenceEqual([Encoded("café/"), Encoded("dir one/")]), $"page 1 prefixes were {Py.Repr(prefixes)}");
        Ensure(first.IsTruncated, $"page 1 IsTruncated was {Py.Repr(first.Member("IsTruncated"))}");
        Ensure(first.Member("NextMarker") == Encoded("dir one/"), $"page 1 NextMarker was {Py.Repr(first.Member("NextMarker"))}");

        var rest = await Get(ctx, bucket, "encoding-type=url&delimiter=%2F&marker=" + Uri.EscapeDataString("dir one/"));
        Ensure(rest.Member("Marker") == Encoded("dir one/"), $"page 2 echoed Marker {Py.Repr(rest.Member("Marker"))}");
        var keys = rest.Keys();
        Ensure(keys.SequenceEqual([Encoded("plain.txt"), Encoded("top&level.txt")]), $"page 2 keys were {Py.Repr(keys)}");
        Ensure(!rest.Has("CommonPrefixes"), $"page 2 repeated prefixes {Py.Repr(rest.Prefixes())}");
        Ensure(!rest.IsTruncated, $"page 2 IsTruncated was {Py.Repr(rest.Member("IsTruncated"))}");
    }

    /// <summary><c>quote_plus(text, safe="/")</c>: a space becomes '+', a literal '+' becomes %2B, and '/' is kept.</summary>
    private static string Encoded(string text)
    {
        var builder = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            var c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-' or '~' or '/')
            {
                builder.Append(c);
            }
            else if (c == ' ')
            {
                builder.Append('+');
            }
            else
            {
                builder.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }
}
