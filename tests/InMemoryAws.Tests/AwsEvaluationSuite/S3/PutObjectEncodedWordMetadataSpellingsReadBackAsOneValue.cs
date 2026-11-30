// Translated from behavioral/s3/check_put_object_encoded_word_metadata_spellings_read_back_as_one_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-encoded-word-metadata-spellings-read-back-as-one-value</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class PutObjectEncodedWordMetadataSpellingsReadBackAsOneValue
{
    private const string Check = "put-object-encoded-word-metadata-spellings-read-back-as-one-value";
    private const string Text = "café";
    private const string QWord = "=?UTF-8?Q?caf=C3=A9?=";
    private const string BWord = "=?UTF-8?B?Y2Fmw6k=?=";

    /// <summary>
    /// Q and B encoded-word spellings of one non-ASCII metadata text read back as one value, and
    /// that value stands for the text; an ASCII-only value reads back verbatim.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-encoded-word-metadata-spellings-read-back-as-one-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mdword-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var label = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in new[] { ("ascii", "AMAZONS3"), ("q-spelling", QWord), ("b-spelling", BWord) })
        {
            var put = new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key };
            put.Metadata.Add("label", value);
            await s3.PutObjectAsync(put);
            var meta = S3Fidelity.UserMetadata((await s3.GetObjectMetadataAsync(bucket, key)).Metadata);
            var names = meta.Keys.Order(StringComparer.Ordinal).ToList();
            Ensure(names.SequenceEqual(["label"]), $"{key}: HeadObject returned metadata keys {Py.Repr(names)}, expected ['label']");
            label[key] = meta["label"];
        }

        Ensure(label["ascii"] == "AMAZONS3", $"the ASCII-only value read back as {Py.Repr(label["ascii"])}, expected 'AMAZONS3'");
        Ensure(
            label["q-spelling"] == label["b-spelling"],
            $"the Q spelling read back as {Py.Repr(label["q-spelling"])} and the B spelling of the same "
            + $"text as {Py.Repr(label["b-spelling"])}; expected one value for both");
        foreach (var key in new[] { "q-spelling", "b-spelling" })
        {
            Ensure(
                TextOf(label[key]) == Text,
                $"{key}: the value read back, {Py.Repr(label[key])}, stands for {Py.Repr(TextOf(label[key]))}, expected {Py.Repr(Text)}");
        }

        using var got = await s3.GetObjectAsync(bucket, "q-spelling");
        var body = await S3Fidelity.ReadBody(got);
        Ensure(body.SequenceEqual("q-spelling"u8.ToArray()), $"GetObject returned body {Py.Repr(body)}, expected b'q-spelling'");
        var gotMeta = S3Fidelity.UserMetadata(got.Metadata);
        Ensure(
            gotMeta.Count == 1 && gotMeta.GetValueOrDefault("label") == label["q-spelling"],
            $"GetObject returned metadata {Py.Repr(gotMeta)}, expected the HeadObject value {Py.Repr(label["q-spelling"])} under 'label'");
    }

    /// <summary>
    /// <c>_text_of(value)</c>: the text an RFC 2047 header value stands for (Python's
    /// <c>email.header.make_header(email.header.decode_header(value))</c>).
    /// </summary>
    private static string TextOf(string value) =>
        EncodedWord().Replace(value, m =>
        {
            var charset = Encoding.GetEncoding(m.Groups[1].Value);
            var data = m.Groups[3].Value;
            byte[] bytes;
            if (m.Groups[2].Value is "B" or "b")
            {
                bytes = Convert.FromBase64String(data);
            }
            else
            {
                var decoded = new List<byte>();
                for (var i = 0; i < data.Length; i++)
                {
                    if (data[i] == '=' && i + 2 < data.Length)
                    {
                        decoded.Add(Convert.ToByte(data.Substring(i + 1, 2), 16));
                        i += 2;
                    }
                    else
                    {
                        decoded.Add(data[i] == '_' ? (byte)' ' : (byte)data[i]);
                    }
                }

                bytes = [.. decoded];
            }

            return charset.GetString(bytes);
        });

    [GeneratedRegex(@"=\?([^?]+)\?([BbQq])\?([^?]*)\?=")]
    private static partial Regex EncodedWord();
}
