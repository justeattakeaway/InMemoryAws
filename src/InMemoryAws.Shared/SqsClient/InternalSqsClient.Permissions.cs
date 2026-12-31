#pragma warning disable CS8600, CS8601, CS8602, CS8604, CS8619 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using System.Text.Json.Nodes;
using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

/// <summary>AddPermission and RemovePermission, which edit the queue's Policy.</summary>
internal sealed partial class InternalSqsClient
{
    public AddPermissionResponse AddPermission(AddPermissionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.AddPermission);

        // A statement's action count is checked before its action names.
        if (request.Actions is { Count: > SqsQueueValidation.MaxPermissionActions } tooMany)
        {
            // The trailing space is part of the message SQS returns.
            throw SqsRequestValidation.Error("OverLimit",
                $"{tooMany.Count} Actions were found, maximum allowed is {SqsQueueValidation.MaxPermissionActions}. ");
        }

        SqsQueueValidation.ValidatePermissionActions(request.Actions);

        // A principal is a bare account number; anything else (a root ARN, an IP address) fails SQS's IAM check.
        if (request.AWSAccountIds?.Find(id => !AwsAccountId.IsValid(id)) is { } badPrincipal)
        {
            throw SqsRequestValidation.InvalidParameterValue($"Value [{badPrincipal}] for parameter PrincipalId is invalid. Reason: Unable to verify.");
        }

        var policy = ResourcePolicy.ParseOrEmpty(ResourcePolicyKind.Queue, queue.Attributes?.GetValueOrDefault(InternalQueueAttributeName.Policy), queue.Arn);
        if (policy.HasStatement(request.Label))
        {
            throw SqsRequestValidation.InvalidParameterValue("Label", request.Label, "Already exists.");
        }

        if (policy.StatementCount >= SqsQueueValidation.MaxPolicyStatements)
        {
            throw SqsRequestValidation.Error("OverLimit",
                $"{policy.StatementCount + 1} Statements were found, maximum allowed is {SqsQueueValidation.MaxPolicyStatements}. ");
        }

        var principals = new JsonArray();
        foreach (var accountId in request.AWSAccountIds ?? [])
        {
            principals.Add((JsonNode?)$"arn:aws:iam::{accountId}:root");
        }

        var actions = new JsonArray();
        foreach (var action in request.Actions ?? [])
        {
            actions.Add((JsonNode?)$"SQS:{action}");
        }

        // SQS writes a single principal or action as a plain string, and several as a list.
        var newStatement = new JsonObject
        {
            ["Sid"] = request.Label,
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = SingleOrList(principals) },
            ["Action"] = SingleOrList(actions),
            ["Resource"] = queue.Arn
        };

        queue.Attributes ??= [];
        EditPolicy(queue.Attributes, policy.WithStatement(newStatement));

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.AddPermission, queue.Arn);
        return new AddPermissionResponse().SetCommonProperties();

        static JsonNode SingleOrList(JsonArray values)
        {
            if (values.Count != 1)
            {
                return values;
            }

            var single = values[0]!;
            values.RemoveAt(0);
            return single;
        }
    }

    public RemovePermissionResponse RemovePermission(RemovePermissionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.RemovePermission);

        if (ResourcePolicy.Parse(ResourcePolicyKind.Queue, queue.Attributes?.GetValueOrDefault(InternalQueueAttributeName.Policy)) is not { } policy
            || !policy.HasStatement(request.Label))
        {
            throw SqsRequestValidation.InvalidParameterValue("Label", request.Label, "can't find label on existing policy.");
        }

        // A policy left with no statements is removed.
        var remaining = policy.WithoutStatement(request.Label);
        queue.Attributes ??= [];
        if (remaining.StatementCount > 0)
        {
            EditPolicy(queue.Attributes, remaining);
        }
        else
        {
            queue.Attributes.Remove(InternalQueueAttributeName.Policy);
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.RemovePermission, queue.Arn);
        return new RemovePermissionResponse().SetCommonProperties();
    }

    /// <summary>Stores a policy a permission was added to or removed from, whose principals stay whom they were.</summary>
    private void EditPolicy(Dictionary<string, string> attributes, ResourcePolicy edited)
    {
        var previous = attributes.GetValueOrDefault(InternalQueueAttributeName.Policy);
        var stored = ResourcePolicy.Normalize(ResourcePolicyKind.Queue, edited.ToJson());
        attributes[InternalQueueAttributeName.Policy] = stored;
        _cloud.Iam.Principals.Rebind(previous, stored);
    }

    /// <summary>
    /// Stores a just-written <c>Policy</c> as SQS does: an empty one removes the attribute, and a
    /// bare account-id principal reads back as the account's root ARN.
    /// </summary>
    private void StorePolicy(Dictionary<string, string> attributes)
    {
        if (!attributes.TryGetValue(InternalQueueAttributeName.Policy, out var policy))
        {
            return;
        }

        if (string.IsNullOrEmpty(policy))
        {
            attributes.Remove(InternalQueueAttributeName.Policy);
        }
        else
        {
            var stored = ResourcePolicy.Normalize(ResourcePolicyKind.Queue, policy);
            attributes[InternalQueueAttributeName.Policy] = stored;
            _cloud.Iam.Principals.Bind(stored);
        }
    }

    /// <summary>Refuses a <c>Policy</c> naming a user or role that the cloud's IAM doesn't have.</summary>
    private void CheckPolicyPrincipals(Dictionary<string, string> attributes, string queueArn)
    {
        if (attributes.TryGetValue(InternalQueueAttributeName.Policy, out var policy)
            && _cloud.Iam.Principals.RefusesMissing(policy, queueArn))
        {
            throw SqsQueueValidation.InvalidAttributeValue(InternalQueueAttributeName.Policy);
        }
    }
}
