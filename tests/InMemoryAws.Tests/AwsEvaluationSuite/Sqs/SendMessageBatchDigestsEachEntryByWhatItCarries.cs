// Translated from behavioral/sqs/check_send_message_batch_digests_each_entry_by_what_it_carries.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-digests-each-entry-by-what-it-carries</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class SendMessageBatchDigestsEachEntryByWhatItCarries
{
    private const string Check = "send-message-batch-digests-each-entry-by-what-it-carries";
    private const string Trace = "Root=1-6f1e2d3c-0a1b2c3d4e5f60718293a4b5;Parent=1a2b3c4d5e6f7a8b;Sampled=1";

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex MessageIdPattern();

    private static readonly (string Name, string DataType, string? StringValue, byte[]? BinaryValue)[] AttrSpec =
    [
        ("region-code", "String", "west", null),
        ("Attempt", "Number", "42", null),
        ("blob", "Binary", null, [0x00, 0x01, 0xfe, 0xff]),
        ("label", "String.label", "tagged", null),
    ];

    private static readonly (string Name, string DataType, string? StringValue, byte[]? BinaryValue)[] SysSpec =
    [
        ("AWSTraceHeader", "String", Trace, null),
    ];

    private static Dictionary<string, MessageAttributeValue> Attrs() => AttrSpec.ToDictionary(
        a => a.Name,
        a => new MessageAttributeValue
        {
            DataType = a.DataType, StringValue = a.StringValue, BinaryValue = a.BinaryValue is { } b ? new MemoryStream(b) : null,
        });

    private static Dictionary<string, MessageSystemAttributeValue> Sys() => new()
    {
        ["AWSTraceHeader"] = new() { DataType = "String", StringValue = Trace },
    };

    /// <summary>
    /// Each SendMessageBatch Successful entry carries the body digest, and an attribute or system
    /// attribute digest only when that entry sent some, each recomputable from the documented
    /// encoding; every received message has the MessageId its entry was given.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-digests-each-entry-by-what-it-carries")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-batchmd5-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        (string Id, string Body, bool HasAttrs, bool HasSys)[] entries =
        [
            ("plain", "body of the plain entry", false, false),
            ("attrs", "body with attributes", true, false),
            ("traced", "body with a trace header", false, true),
            ("both", "body with attributes and a trace header", true, true),
        ];
        var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = entries.Select(e => new SendMessageBatchRequestEntry
            {
                Id = e.Id, MessageBody = e.Body,
                MessageAttributes = e.HasAttrs ? Attrs() : null,
                MessageSystemAttributes = e.HasSys ? Sys() : null,
            }).ToList(),
        });
        var failedEntries = resp.Failed ?? [];
        Ensure(failedEntries.Count == 0, $"SendMessageBatch reported Failed entries {SqsFidelity.Repr(failedEntries.Select(f => $"{f.Id}: {f.Code} {f.Message}"))}");
        var byId = (resp.Successful ?? []).ToDictionary(e => e.Id);
        var gotIds = byId.Keys.Order(StringComparer.Ordinal).ToList();
        var wantIds = entries.Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(gotIds.SequenceEqual(wantIds), $"Successful Ids were {SqsFidelity.Repr(gotIds)}, expected {SqsFidelity.Repr(wantIds)}");
        var messageIds = byId.Values.Select(e => e.MessageId).ToList();
        Ensure(messageIds.Distinct().Count() == entries.Length,
            $"expected {entries.Length} distinct MessageIds, got {messageIds.Distinct().Count()}");
        var malformed = byId.Where(kv => !MessageIdPattern().IsMatch(kv.Value.MessageId ?? "")).Select(kv => kv.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(malformed.Count == 0, $"entries {SqsFidelity.Repr(malformed)} carry a MessageId that is not a lowercase UUID");

        foreach (var sent in entries)
        {
            var got = byId[sent.Id];
            var bodyMd5 = Md5Hex(Encoding.UTF8.GetBytes(sent.Body));
            Ensure(got.MD5OfMessageBody == bodyMd5, $"{sent.Id}: MD5OfMessageBody '{got.MD5OfMessageBody}', expected '{bodyMd5}'");
            var wantAttrs = sent.HasAttrs ? Digest(AttrSpec) : null;
            Ensure(got.MD5OfMessageAttributes == wantAttrs,
                $"{sent.Id}: MD5OfMessageAttributes {Py(got.MD5OfMessageAttributes)}, expected {Py(wantAttrs)}");
            var wantSys = sent.HasSys ? Digest(SysSpec) : null;
            Ensure(got.MD5OfMessageSystemAttributes == wantSys,
                $"{sent.Id}: MD5OfMessageSystemAttributes {Py(got.MD5OfMessageSystemAttributes)}, expected {Py(wantSys)}");
        }

        var received = await ReceiveEach(sqs, url, entries.Length);
        foreach (var sent in entries)
        {
            var msg = received.GetValueOrDefault(sent.Body);
            Ensure(msg is not null, $"{sent.Id}: its body never arrived; got {SqsFidelity.Repr(received.Keys.Order(StringComparer.Ordinal))}");
            Ensure(msg.MessageId == byId[sent.Id].MessageId, $"{sent.Id}: received under a MessageId other than the one the batch returned");
            Ensure(msg.MD5OfMessageAttributes == byId[sent.Id].MD5OfMessageAttributes,
                $"{sent.Id}: received MD5OfMessageAttributes {Py(msg.MD5OfMessageAttributes)}, batch said {Py(byId[sent.Id].MD5OfMessageAttributes)}");
            var trace = msg.Attributes?.GetValueOrDefault("AWSTraceHeader");
            var wantTrace = sent.HasSys ? Trace : null;
            Ensure(trace == wantTrace, $"{sent.Id}: AWSTraceHeader {Py(trace)}, expected {Py(wantTrace)}");
        }
    }

    private static string Py(string? s) => s is null ? "None" : $"'{s}'";

    private static string Md5Hex(byte[] data) => Convert.ToHexStringLower(MD5.HashData(data));

    private static void Field(MemoryStream buf, byte[] data)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)data.Length);
        buf.Write(size);
        buf.Write(data);
    }

    /// <summary>MD5 over the attributes sorted by name: name, type, transport byte and value, each sized.</summary>
    private static string Digest((string Name, string DataType, string? StringValue, byte[]? BinaryValue)[] attrs)
    {
        using var buf = new MemoryStream();
        foreach (var attr in attrs.OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            Field(buf, Encoding.UTF8.GetBytes(attr.Name));
            Field(buf, Encoding.UTF8.GetBytes(attr.DataType));
            if (attr.DataType.StartsWith("Binary", StringComparison.Ordinal))
            {
                buf.WriteByte(2);
                Field(buf, attr.BinaryValue!);
            }
            else
            {
                buf.WriteByte(1);
                Field(buf, Encoding.UTF8.GetBytes(attr.StringValue!));
            }
        }

        return Md5Hex(buf.ToArray());
    }

    /// <summary>Messages by body from <paramref name="count"/> one-message long polls, each deleted once read.</summary>
    private static async Task<Dictionary<string, Message>> ReceiveEach(AmazonSQSClient sqs, string url, int count)
    {
        Dictionary<string, Message> got = [];
        for (var i = 0; i < count; i++)
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 20,
                MessageAttributeNames = ["All"], MessageSystemAttributeNames = ["AWSTraceHeader"],
            })).Messages ?? [])
            {
                got[m.Body] = m;
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return got;
    }
}
