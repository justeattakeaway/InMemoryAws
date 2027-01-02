using System.Net;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Shouldly;

namespace InMemoryAws.Tests.Iam;

/// <summary>
/// Publishing to a topic of another account, which both accounts must allow: the topic's policy, and the policies of a
/// user or session that publishes.
/// </summary>
public sealed class CrossAccountTests : IDisposable
{
    private const string Caller = "111111111111";
    private const string Owner = "222222222222";
    private const string Topic = $"arn:aws:sns:us-east-1:{Owner}:shared";

    private readonly AwsAccounts _accounts = new();
    private readonly InMemoryAwsCloud _caller;
    private readonly InMemoryAwsCloud _owner;
    private readonly AmazonIdentityManagementServiceClient _callerIam;
    private readonly AmazonSimpleNotificationServiceClient _callerRoot;
    private readonly AmazonSimpleNotificationServiceClient _ownerSns;
    private readonly AmazonSQSClient _ownerSqs;

    public CrossAccountTests()
    {
        _caller = Cloud(Caller);
        _owner = Cloud(Owner);
        _callerIam = _caller.CreateIamClient();
        _callerRoot = _caller.CreateSnsClient();
        _ownerSns = _owner.CreateSnsClient();
        _ownerSqs = _owner.CreateSqsClient();
    }

    public void Dispose()
    {
        _callerIam.Dispose();
        _callerRoot.Dispose();
        _ownerSns.Dispose();
        _ownerSqs.Dispose();
    }

    [Test]
    [Arguments($"arn:aws:iam::{Caller}:root")]
    [Arguments(Caller)]
    [Arguments("*")]
    public async Task TheRootUserMayPublishWhenTheTopicAdmitsItsAccount(string principal)
    {
        var queue = await ShareAsync(Allow(principal));

        await _callerRoot.PublishAsync(Topic, "one");
        var batch = await _callerRoot.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = Topic,
            PublishBatchRequestEntries = [new() { Id = "1", Message = "two" }, new() { Id = "2", Message = "three" }],
        });

        batch.Successful.Count.ShouldBe(2);
        (await ReceiveAsync(queue)).ShouldBe(["one", "three", "two"]);
    }

    [Test]
    [Arguments(null)]
    [Arguments("arn:aws:iam::333333333333:root")]
    public async Task TheRootUserMayNotPublishWhenTheTopicDoesNotAdmitItsAccount(string? principal)
    {
        var queue = await ShareAsync(principal is null ? null : Allow(principal));

        (await RefusedAsync(_callerRoot)).ShouldBe(
            $"User: arn:aws:iam::{Caller}:root is not authorized to perform: SNS:Publish on resource: {Topic} " +
            "because no resource-based policy allows the SNS:Publish action");
        (await Should.ThrowAsync<AuthorizationErrorException>(() => _callerRoot.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = Topic,
            PublishBatchRequestEntries = [new() { Id = "1", Message = "hi" }],
        }))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await ReceiveAsync(queue)).ShouldBeEmpty();
    }

    [Test]
    [Arguments("root", true, null)]
    [Arguments("user/alice", true, null)]
    [Arguments("root", false, "because no identity-based policy allows the SNS:Publish action")]
    [Arguments("user/alice", false, "because no identity-based policy allows the SNS:Publish action")]
    [Arguments("user/bob", true, "because no resource-based policy allows the SNS:Publish action")]
    public async Task AUserNeedsBothItsOwnPoliciesAndTheTopics(string admitted, bool allowed, string? refusal)
    {
        using var alice = _caller.CreateSnsClient(await UserAsync("alice", allowed ? AllowPublish : null));
        await UserAsync("bob");
        var queue = await ShareAsync(Allow($"arn:aws:iam::{Caller}:{admitted}"));

        if (refusal is null)
        {
            await alice.PublishAsync(Topic, "hi");
            (await ReceiveAsync(queue)).ShouldBe(["hi"]);
        }
        else
        {
            (await RefusedAsync(alice)).ShouldEndWith(refusal);
            (await ReceiveAsync(queue)).ShouldBeEmpty();
        }
    }

    [Test]
    public async Task APolicyThatAdmitsAUserDoesNotAdmitTheRootUser()
    {
        await UserAsync("alice");
        await ShareAsync(Allow($"arn:aws:iam::{Caller}:user/alice"));

        (await RefusedAsync(_callerRoot)).ShouldEndWith("because no resource-based policy allows the SNS:Publish action");
    }

    [Test]
    [Arguments($"arn:aws:iam::{Caller}:role/publisher")]
    [Arguments($"arn:aws:sts::{Caller}:assumed-role/publisher/job")]
    public async Task ASessionOfARoleNeedsBothToo(string admitted)
    {
        await RoleAsync("publisher", AllowPublish);
        await ShareAsync(Allow(admitted));
        using var session = _caller.CreateSnsClient(await AssumeAsync("publisher"));
        using var scopedDown = _caller.CreateSnsClient(await AssumeAsync("publisher", """
            {"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"sqs:*","Resource":"*"}]}
            """));

        await session.PublishAsync(Topic, "hi");

        // In its own account a session that a resource's policy names isn't held to its session policy.
        (await RefusedAsync(scopedDown)).ShouldEndWith("because no session policy allows the SNS:Publish action");

        await _callerIam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = "publisher", PolicyName = "inline" });
        (await RefusedAsync(session)).ShouldEndWith("because no identity-based policy allows the SNS:Publish action");
    }

    [Test]
    public async Task ADenyInEitherAccountRefusesAPublish()
    {
        using var alice = _caller.CreateSnsClient(await UserAsync("alice", """
            {"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"*","Resource":"*"},
            {"Effect":"Deny","Action":"sns:*","Resource":"*","Condition":{"StringNotEquals":{"aws:ResourceAccount":"111111111111"}}}]}
            """));
        await ShareAsync(Allow("*"));

        (await RefusedAsync(alice)).ShouldEndWith("with an explicit deny in an identity-based policy");

        await SetPolicyAsync(Statements(
            Statement("Allow", "*"),
            Statement("Deny", $"arn:aws:iam::{Caller}:root")));
        (await RefusedAsync(_callerRoot)).ShouldEndWith("with an explicit deny in a resource-based policy");
    }

    [Test]
    [Arguments("StringEquals", "aws:PrincipalAccount", Caller, true)]
    [Arguments("StringEquals", "aws:PrincipalAccount", Owner, false)]
    [Arguments("ArnLike", "aws:PrincipalArn", $"arn:aws:iam::{Caller}:*", true)]
    [Arguments("StringEquals", "aws:ResourceAccount", Owner, true)]
    // Only a service's requests have a source account.
    [Arguments("StringEquals", "aws:SourceAccount", Caller, false)]
    public async Task TheTopicsPolicySeesWhoIsCalling(string comparison, string key, string value, bool admitted)
    {
        await ShareAsync(Statements(Statement("Allow", "*", $$"""{"{{comparison}}": {"{{key}}": "{{value}}"} }""")));

        if (admitted)
        {
            await _callerRoot.PublishAsync(Topic, "hi");
        }
        else
        {
            await RefusedAsync(_callerRoot);
        }
    }

    [Test]
    public async Task APolicyDoesNotAdmitASuccessorOfTheUserItNamed()
    {
        using var first = _caller.CreateSnsClient(await UserAsync("alice", AllowPublish));
        await ShareAsync(Allow($"arn:aws:iam::{Caller}:user/alice"));
        await first.PublishAsync(Topic, "hi");

        await DeleteUserAsync("alice");
        using var second = _caller.CreateSnsClient(await UserAsync("alice", AllowPublish));
        (await RefusedAsync(second)).ShouldEndWith("because no resource-based policy allows the SNS:Publish action");

        await SetPolicyAsync(Allow($"arn:aws:iam::{Caller}:user/alice"));
        await second.PublishAsync(Topic, "hi");
    }

    [Test]
    public async Task APolicyMayNameSomeoneInAnAccountThatIsNotServedButNotAMissingUserOfOneThatIs()
    {
        await ShareAsync(Allow("arn:aws:iam::333333333333:user/alice"));

        var refused = await Should.ThrowAsync<InvalidParameterException>(() => SetPolicyAsync(Allow($"arn:aws:iam::{Caller}:user/nobody")));

        refused.Message.ShouldBe("Invalid parameter: Policy Error: PrincipalNotFound");
        _accounts.Find("333333333333").ShouldBeNull();
    }

    [Test]
    public async Task UnderAuditAPublishIsServedAndRecordedInTheCallersAccount()
    {
        const string other = "444444444444";
        var cloud = Cloud(other, IamEnforcement.Audit);
        using var root = cloud.CreateSnsClient();
        var queue = await ShareAsync(null);

        await root.PublishAsync(Topic, "hi");

        (await ReceiveAsync(queue)).ShouldBe(["hi"]);
        cloud.IamAudit.Entries.ShouldHaveSingleItem().ToString().ShouldBe(
            $"arn:aws:iam::{other}:root is not authorized to perform: sns:Publish on resource: {Topic} " +
            "because no resource-based policy allows the SNS:Publish action");
        _owner.IamAudit.Entries.ShouldBeEmpty();

        // A Deny is enforced at either level.
        await SetPolicyAsync(Statements(Statement("Allow", "*"), Statement("Deny", other)));
        await RefusedAsync(root);
    }

    [Test]
    public async Task ACloudOnItsOwnHasNoOtherAccounts()
    {
        using var root = new InMemoryAwsCloud { CurrentAccountId = Caller }.CreateSnsClient();
        await ShareAsync(Allow("*"));

        var refused = await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(() => root.PublishAsync(Topic, "hi"));

        refused.ErrorCode.ShouldBe("InvalidClientTokenId");
    }

    private const string AllowPublish = $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"sns:Publish","Resource":"{{Topic}}"}]}""";

    private InMemoryAwsCloud Cloud(string account, IamEnforcement enforcement = IamEnforcement.Strict) =>
        _accounts.GetOrAdd(account, id => new InMemoryAwsCloud { CurrentAccountId = id, Accounts = _accounts, IamEnforcement = enforcement });

    /// <summary>Creates the owner's topic, with a queue subscribed to it, and answers the queue's URL.</summary>
    private async Task<string> ShareAsync(string? policy)
    {
        await _ownerSns.CreateTopicAsync("shared");
        if (policy is not null)
        {
            await SetPolicyAsync(policy);
        }

        var queue = $"arn:aws:sqs:us-east-1:{Owner}:inbox";
        var url = (await _ownerSqs.CreateQueueAsync(new Amazon.SQS.Model.CreateQueueRequest
        {
            QueueName = "inbox",
            Attributes = new() { ["Policy"] = """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"Service":"sns.amazonaws.com"},"Action":"sqs:SendMessage","Resource":"*"}]}""" },
        })).QueueUrl;
        await _ownerSns.SubscribeAsync(new SubscribeRequest(Topic, "sqs", queue) { Attributes = new() { ["RawMessageDelivery"] = "true" } });
        return url;
    }

    private async Task<string[]> ReceiveAsync(string queue) =>
        [.. ((await _ownerSqs.ReceiveMessageAsync(new Amazon.SQS.Model.ReceiveMessageRequest(queue) { MaxNumberOfMessages = 10 })).Messages ?? [])
            .Select(message => message.Body).Order(StringComparer.Ordinal)];

    private Task<SetTopicAttributesResponse> SetPolicyAsync(string policy) => _ownerSns.SetTopicAttributesAsync(Topic, "Policy", policy);

    private static async Task<string> RefusedAsync(AmazonSimpleNotificationServiceClient client)
    {
        var refused = await Should.ThrowAsync<AuthorizationErrorException>(() => client.PublishAsync(Topic, "hi"));
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        return refused.Message;
    }

    private static string Allow(string principal) => Statements(Statement("Allow", principal));

    private static string Statements(params string[] statements) => $$"""{"Version":"2012-10-17","Statement":[{{string.Join(",", statements)}}]}""";

    private static string Statement(string effect, string principal, string condition = "{}") =>
        $$"""{"Sid":"{{effect}}","Effect":"{{effect}}","Principal":{"AWS":"{{principal}}"},"Action":"sns:Publish","Resource":"{{Topic}}","Condition":{{condition}}}""";

    private async Task<BasicAWSCredentials> UserAsync(string name, string? policy = null)
    {
        await _callerIam.CreateUserAsync(new CreateUserRequest(name));
        if (policy is not null)
        {
            await _callerIam.PutUserPolicyAsync(new PutUserPolicyRequest(name, "inline", policy));
        }

        var key = (await _callerIam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        return new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
    }

    private async Task DeleteUserAsync(string name)
    {
        await _callerIam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest(name, "inline"));
        foreach (var key in (await _callerIam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })).AccessKeyMetadata)
        {
            await _callerIam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest(key.AccessKeyId) { UserName = name });
        }

        await _callerIam.DeleteUserAsync(new DeleteUserRequest(name));
    }

    private async Task RoleAsync(string name, string policy)
    {
        await _callerIam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":"{{Caller}}"},"Action":"sts:AssumeRole"}]}""",
        });
        await _callerIam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "inline", PolicyDocument = policy });
    }

    /// <summary>A session of the role, which only a user can begin: AWS refuses AssumeRole to the root user.</summary>
    private async Task<Credentials> AssumeAsync(string role, string? sessionPolicy = null)
    {
        using var sts = _caller.CreateStsClient(await UserAsync("user-" + Guid.NewGuid().ToString("N"),
            """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"sts:AssumeRole","Resource":"*"}]}"""));
        return (await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = $"arn:aws:iam::{Caller}:role/{role}",
            RoleSessionName = "job",
            Policy = sessionPolicy,
        })).Credentials;
    }
}
