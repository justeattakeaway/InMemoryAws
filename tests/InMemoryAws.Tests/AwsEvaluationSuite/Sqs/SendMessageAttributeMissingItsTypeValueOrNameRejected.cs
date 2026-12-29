// Translated from behavioral/sqs/check_send_message_attribute_missing_its_type_value_or_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-attribute-missing-its-type-value-or-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageAttributeMissingItsTypeValueOrNameRejected
{
    private const string Check = "send-message-attribute-missing-its-type-value-or-name-rejected";

    /// <summary>
    /// SendMessage refuses a user attribute with no or an empty type, no or an empty value, or an
    /// empty name, each with its own message, and enqueues none of them; a complete attribute
    /// beside them is delivered with its name, type and value.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-attribute-missing-its-type-value-or-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = await Create(ctx, sqs, FidelityContext.UniqueName("sim2real-attrparts-"), Check);

        const string name = "colour";
        const string noType = $"Message (user) attribute '{name}' must contain a non-empty attribute type.";
        const string noString = $"Message (user) attribute '{name}' must contain a non-empty value of type 'String'.";
        const string noNumber = $"Message (user) attribute '{name}' must contain a non-empty value of type 'Number'.";
        const string noName = "The request must contain non-empty message (user) attribute names.";

        Task<(string? Code, string Message)> Send(string label, string key, SqsAttributeDict attr) =>
            SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"refused-{label}", MessageAttributes = new() { [key] = attr.ToMessageAttribute() },
            }), $"{label}: the send was accepted, expected a refusal");

        (string? Code, string Message) got;
        foreach (var (label, attr) in new (string, SqsAttributeDict)[] { ("type-absent", new(null, "blue")), ("type-empty", new("", "blue")) })
        {
            got = await Send(label, name, attr);
            Ensure(got == ("InvalidParameterValue", noType), $"{label}: got {got}, expected '{noType}'");
        }

        foreach (var (label, attr) in new (string, SqsAttributeDict)[] { ("string-value-absent", new("String")), ("string-value-empty", new("String", "")) })
        {
            got = await Send(label, name, attr);
            Ensure(got == ("InvalidParameterValue", noString), $"{label}: got {got}, expected '{noString}'");
        }

        got = await Send("number-value-absent", name, new("Number"));
        Ensure(got == ("InvalidParameterValue", noNumber), $"Number without a value gave {got}");
        got = await Send("name-empty", "", new("String", "blue"));
        Ensure(got == ("InvalidParameterValue", noName), $"an empty attribute name gave {got}");

        var sent = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "accepted", MessageAttributes = new() { [name] = new() { DataType = "String", StringValue = "blue" } },
        });
        Ensure(FullMatch(Uuid, sent.MessageId), $"the complete attribute's send returned MessageId '{sent.MessageId}', not a UUID");

        var budget = Budget(ctx, 5.0, 60.0, 20.0);
        var clock = FidelityTime.StartNew();
        HashSet<string> bodies = [];
        Message? delivered = null;
        var emptyPolls = 0;
        // Drain until two long polls in a row come back empty, so a refused body enqueued behind
        // the accepted one is still seen; each received message stays hidden for the check's length.
        while (delivered is null || emptyPolls < 2)
        {
            var page = await Receive(sqs, url, max: 10, wait: 2, visibility: 120, attributes: ["All"]);
            emptyPolls = page.Count > 0 ? 0 : emptyPolls + 1;
            foreach (var m in page)
            {
                bodies.Add(m.Body);
                if (m.Body == "accepted")
                {
                    delivered ??= m;
                }
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail("the queue was not drained before the deadline; accepted arrived: " +
                    $"{delivered is not null}, received bodies {Sorted(bodies)}");
            }
        }

        var refusedSeen = bodies.Where(b => b.StartsWith("refused-", StringComparison.Ordinal)).ToList();
        Ensure(refusedSeen.Count == 0, $"refused sends were enqueued: {Sorted(refusedSeen)}");
        var shape = (delivered.MessageAttributes ?? []).Select(a => (a.Key, a.Value.DataType, a.Value.StringValue)).ToList();
        Ensure(shape.SequenceEqual([(name, "String", "blue")]),
            $"the delivered attributes were {Py.Repr(shape)}, expected {{'{name}': ('String', 'blue')}}");
    }
}
