// Translated from behavioral/sqs/check_number_attribute_reads_back_normalized_and_its_digest_follows.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.number-attribute-reads-back-normalized-and-its-digest-follows</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumberAttributeReadsBackNormalizedAndItsDigestFollows
{
    private const string Check = "number-attribute-reads-back-normalized-and-its-digest-follows";

    // Non-canonical spellings: padded zeros, an explicit plus, a negative zero, an exponent.
    private static readonly string[] Spellings = ["007.500", "-00.10", "+5", "-0", "12.50E2", "100.0"];
    private const string Attr = "qty";

    // _canonical(): leading and trailing zeros, a plus sign and an exponent removed; zero has no sign.
    private static readonly Dictionary<string, string> Canonical = new()
    {
        ["007.500"] = "7.5",
        ["-00.10"] = "-0.1",
        ["+5"] = "5",
        ["-0"] = "0",
        ["12.50E2"] = "1250",
        ["100.0"] = "100",
    };

    /// <summary>
    /// A Number attribute is stored in canonical form: SendMessage digests the value as sent, while
    /// ReceiveMessage returns the zero-stripped value and digests that, so the two MD5s differ.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// </summary>
    [Test]
    [DisplayName("sqs.number-attribute-reads-back-normalized-and-its-digest-follows")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-numnorm-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        for (var index = 0; index < Spellings.Length; index++)
        {
            var spelling = Spellings[index];
            var sent = await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url,
                MessageBody = $"m{index}",
                MessageAttributes = new() { [Attr] = new MessageAttributeValue { DataType = "Number", StringValue = spelling } },
            });
            var want = Digest(Attr, spelling);
            Ensure(sent.MD5OfMessageAttributes == want,
                $"SendMessage digest for '{spelling}' was '{sent.MD5OfMessageAttributes}', " +
                $"expected '{want}' over the value as sent");
        }

        var stored = await Drain(sqs, url, Spellings.Length);
        var bodies = Enumerable.Range(0, Spellings.Length).Select(i => $"m{i}").Order(StringComparer.Ordinal);
        Ensure(stored.Keys.Order(StringComparer.Ordinal).SequenceEqual(bodies),
            $"received bodies [{string.Join(", ", stored.Keys.Order(StringComparer.Ordinal).Select(k => $"'{k}'"))}], expected one per spelling sent");
        for (var index = 0; index < Spellings.Length; index++)
        {
            var spelling = Spellings[index];
            var (value, md5) = stored[$"m{index}"];
            var canon = Canonical[spelling];
            Ensure(value == canon, $"'{spelling}' read back as '{value}', expected '{canon}'");
            Ensure(md5 == Digest(Attr, canon),
                $"ReceiveMessage digest for '{spelling}' was '{md5}', expected " +
                $"'{Digest(Attr, canon)}' over the stored '{canon}'");
            Ensure(md5 != Digest(Attr, spelling),
                $"ReceiveMessage digest for '{spelling}' matched the value as sent, not as stored");
        }
    }

    /// <summary>MD5 of one Number attribute in the documented length-prefixed attribute encoding.</summary>
    private static string Digest(string name, string value)
    {
        using var buf = new MemoryStream();
        void Prefixed(string part)
        {
            var raw = Encoding.UTF8.GetBytes(part);
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(length, (uint)raw.Length);
            buf.Write(length);
            buf.Write(raw);
        }

        Prefixed(name);
        Prefixed("Number");
        buf.WriteByte(1);
        Prefixed(value);
#pragma warning disable CA5351 // The digest SQS documents is MD5.
        return Convert.ToHexStringLower(MD5.HashData(buf.ToArray()));
#pragma warning restore CA5351
    }

    /// <summary>Body -> (stored value, MD5OfMessageAttributes) for each message, deleting as read.</summary>
    private static async Task<Dictionary<string, (string Value, string Md5)>> Drain(AmazonSQSClient sqs, string url, int want)
    {
        Dictionary<string, (string, string)> seen = [];
        for (var i = 0; i < 15; i++)
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageAttributeNames = ["All"],
            })).Messages ?? [];
            foreach (var msg in batch)
            {
                seen[msg.Body] = (msg.MessageAttributes[Attr].StringValue, msg.MD5OfMessageAttributes);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }

            if (seen.Count >= want && batch.Count == 0)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"received [{string.Join(", ", seen.Keys.Order(StringComparer.Ordinal).Select(k => $"'{k}'"))}] before the drain budget ran out");
    }
}
