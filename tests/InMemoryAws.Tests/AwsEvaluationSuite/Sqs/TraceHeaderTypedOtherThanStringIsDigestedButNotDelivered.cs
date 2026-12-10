// Translated from behavioral/sqs/check_trace_header_typed_other_than_string_is_digested_but_not_delivered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.trace-header-typed-other-than-string-is-digested-but-not-delivered</summary>
[Category("AwsEvaluationSuite")]
public sealed class TraceHeaderTypedOtherThanStringIsDigestedButNotDelivered
{
    private const string Header = "Root=1-6761f0a3-5e4d3c2b1a0f9e8d7c6b5a49;Parent=7c6b5a4938271605;Sampled=1";

    // body -> (DataType, value, is_binary); only the String-typed header is a trace header on receipt.
    private static readonly (string Body, string DataType, string Value, bool IsBinary)[] Sends =
    [
        ("declared String", "String", Header, false),
        ("declared Binary", "Binary", Header, true),
        ("declared Number", "Number", "1024", false),
        ("declared String.trace", "String.trace", Header, false),
    ];

    /// <summary>
    /// An AWSTraceHeader typed Binary, Number or String.&lt;label&gt; is accepted and digested like any
    /// attribute, yet its message arrives without AWSTraceHeader; only a String-typed one is delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.trace-header-typed-other-than-string-is-digested-but-not-delivered")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-sqs-trtype-"),
            Tags = new() { ["sim2real"] = "trace-header-declared-types" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        foreach (var (body, dataType, value, isBinary) in Sends)
        {
            var attr = new MessageSystemAttributeValue { DataType = dataType };
            if (isBinary)
            {
                attr.BinaryValue = new MemoryStream(Encoding.UTF8.GetBytes(value));
            }
            else
            {
                attr.StringValue = value;
            }

            var sent = await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = body, MessageSystemAttributes = new() { ["AWSTraceHeader"] = attr },
            });
            var want = SystemDigest(dataType, Encoding.UTF8.GetBytes(value), isBinary);
            var got = sent.MD5OfMessageSystemAttributes;
            Ensure(got == want, $"'{body}': MD5OfMessageSystemAttributes '{got}', computed '{want}'");
        }

        var arrived = await Drain(sqs, url, [.. Sends.Select(s => s.Body)]);
        var traced = arrived.ToDictionary(p => p.Key, p => (p.Value.Attributes ?? []).GetValueOrDefault("AWSTraceHeader"));
        var expected = Sends.ToDictionary(s => s.Body, s => s.Body == "declared String" ? Header : null);
        Ensure(traced.Count == expected.Count && expected.All(p => traced.TryGetValue(p.Key, out var v) && v == p.Value),
            $"AWSTraceHeader on delivery {Show(traced)}, expected {Show(expected)}");
    }

    private static string Show(Dictionary<string, string?> values) =>
        "{" + string.Join(", ", values.Select(p => $"'{p.Key}': {(p.Value is null ? "None" : $"'{p.Value}'")}")) + "}";

    /// <summary>MD5 over the length-prefixed name, type, transport byte and value of one attribute.</summary>
    private static string SystemDigest(string dataType, byte[] value, bool isBinary)
    {
        using var packed = new MemoryStream();
        void Prefixed(byte[] raw)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(length, (uint)raw.Length);
            packed.Write(length);
            packed.Write(raw);
        }

        Prefixed("AWSTraceHeader"u8.ToArray());
        Prefixed(Encoding.UTF8.GetBytes(dataType));
        packed.WriteByte(isBinary ? (byte)2 : (byte)1);
        Prefixed(value);
#pragma warning disable CA5351 // The digest SQS documents is MD5.
        return Convert.ToHexStringLower(MD5.HashData(packed.ToArray()));
#pragma warning restore CA5351
    }

    /// <summary>Receive and delete until every body in bodies arrived; body -> message.</summary>
    private static async Task<Dictionary<string, Message>> Drain(AmazonSQSClient sqs, string url, HashSet<string> bodies, double budgetSeconds = 60.0)
    {
        Dictionary<string, Message> arrived = [];
        var deadline = FidelityTime.StartNew();
        while (!bodies.IsSubsetOf(arrived.Keys) && deadline.Elapsed < TimeSpan.FromSeconds(budgetSeconds))
        {
            var batch = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["AWSTraceHeader"],
            });
            foreach (var msg in batch.Messages ?? [])
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
                arrived[msg.Body] = msg;
            }
        }

        var missing = bodies.Except(arrived.Keys).Order(StringComparer.Ordinal).ToList();
        Ensure(missing.Count == 0,
            $"never delivered within {budgetSeconds}s: [{string.Join(", ", missing)}]; got [{string.Join(", ", arrived.Keys.Order(StringComparer.Ordinal))}]");
        return arrived;
    }
}
