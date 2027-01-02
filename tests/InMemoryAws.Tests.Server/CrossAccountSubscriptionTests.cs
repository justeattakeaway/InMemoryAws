using System.Net;
using System.Text.Json;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using InMemoryAws.Server;
using Microsoft.AspNetCore.Http.HttpResults;
using Shouldly;

namespace InMemoryAws.Tests.Server;

/// <summary>
/// A topic of one account with a queue of another subscribed to it, as AWS documents it:
/// <list type="bullet">
/// <item>who must confirm, and how: https://docs.aws.amazon.com/sns/latest/dg/sns-send-message-to-sqs-cross-account.html</item>
/// <item>the policies each side needs: https://repost.aws/knowledge-center/sns-and-sqs-cross-account-subscription</item>
/// <item>who owns the subscription, and so sees it: https://repost.aws/knowledge-center/sns-sqs-authorization-error</item>
/// <item>unsubscribing by someone else: https://repost.aws/knowledge-center/sns-cross-account-subscription</item>
/// </list>
/// The refusal of an anonymous unsubscribe, and how a subscription shows once it is deleted, are as AWS's emulator evaluation
/// suite finds them for an HTTPS endpoint (<c>sns.authenticate-on-unsubscribe-refuses-the-anonymous-unsubscribe-url</c> and
/// <c>iam__lambda__sns__sqs.unsubscribe-confirmation-posts-only-for-the-anonymous-flow-and-its-token-reconfirms</c>).
/// </summary>
public sealed class CrossAccountSubscriptionTests : CrossAccountServer
{
    private const string TopicAccount = Owner;
    private const string QueueAccount = Caller;
    private const string Topic = $"arn:aws:sns:us-east-1:{TopicAccount}:news";
    private const string Queue = $"arn:aws:sqs:us-east-1:{QueueAccount}:inbox";

    private AmazonSimpleNotificationServiceClient _topicSns = null!;
    private AmazonSimpleNotificationServiceClient _queueSns = null!;
    private string _inbox = null!;

    [Before(Test)]
    public async Task CreateTopicAndQueue()
    {
        _topicSns = Sns(Root(TopicAccount));
        _queueSns = Sns(Root(QueueAccount));
        await _topicSns.CreateTopicAsync("news");
        _inbox = await CreateQueueAsync("inbox", AllowTopic(Queue));
    }

    [After(Test)]
    public void DisposeClients()
    {
        _topicSns.Dispose();
        _queueSns.Dispose();
    }

    [Test]
    public async Task AQueueItsOwnerSubscribesNeedsNoConfirmation()
    {
        await AllowSubscribeAsync(QueueAccount);

        var subscription = await SubscribeAsync(_queueSns);
        await _topicSns.PublishAsync(Topic, "hello");

        subscription.ShouldStartWith(Topic + ":");
        var notification = (await ReceiveAsync()).ShouldHaveSingleItem();
        notification.GetProperty("Type").GetString().ShouldBe("Notification");
        notification.GetProperty("TopicArn").GetString().ShouldBe(Topic);
        notification.GetProperty("Message").GetString().ShouldBe("hello");
    }

    [Test]
    public async Task ATopicAdmitsNoSubscriberOfAnotherAccountUnlessItsPolicySaysSo()
    {
        var refused = await Should.ThrowAsync<AuthorizationErrorException>(() => SubscribeAsync(_queueSns));

        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        refused.Message.ShouldBe(
            $"User: arn:aws:iam::{QueueAccount}:root is not authorized to perform: SNS:Subscribe on resource: {Topic} " +
            "because no resource-based policy allows the SNS:Subscribe action");
        (await ListAsync(_topicSns)).ShouldBeEmpty();
    }

    [Test]
    public async Task AUserOfTheQueuesAccountAlsoNeedsAPolicyOfItsOwn()
    {
        await AllowSubscribeAsync(QueueAccount);
        using var reader = Sns(await UserAsync("reader", "sns:List*"));
        using var subscriber = Sns(await UserAsync("subscriber", "sns:Subscribe"));

        var refused = await Should.ThrowAsync<AuthorizationErrorException>(() => SubscribeAsync(reader));
        await SubscribeAsync(subscriber);

        refused.Message.ShouldContain("because no identity-based policy allows the SNS:Subscribe action");
        (await ListAsync(_topicSns)).ShouldHaveSingleItem().Owner.ShouldBe(QueueAccount);
    }

    [Test]
    public async Task AQueueAnotherAccountSubscribesGetsNothingUntilTheLinkItIsSentIsVisited()
    {
        (await SubscribeAsync(_topicSns)).ShouldBe("pending confirmation");
        await _topicSns.PublishAsync(Topic, "too early");

        var confirmation = (await ReceiveAsync()).ShouldHaveSingleItem();
        confirmation.GetProperty("Type").GetString().ShouldBe("SubscriptionConfirmation");
        confirmation.GetProperty("TopicArn").GetString().ShouldBe(Topic);
        confirmation.GetProperty("Message").GetString().ShouldBe(
            $"You have chosen to subscribe to the topic {Topic}.\nTo confirm the subscription, visit the SubscribeURL included in this message.");
        (await ListAsync(_topicSns)).ShouldHaveSingleItem().SubscriptionArn.ShouldBe("PendingConfirmation");

        (await VisitAsync(confirmation.GetProperty("SubscribeURL"))).Status.ShouldBe(HttpStatusCode.OK);
        await _topicSns.PublishAsync(Topic, "hello");

        (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("Message").GetString().ShouldBe("hello");
        var subscription = (await ListAsync(_topicSns)).ShouldHaveSingleItem();
        subscription.Owner.ShouldBe(TopicAccount);
        (await _topicSns.GetSubscriptionAttributesAsync(subscription.SubscriptionArn)).Attributes["ConfirmationWasAuthenticated"].ShouldBe("false");
    }

    [Test]
    [Arguments(TopicAccount)]
    [Arguments(QueueAccount)]
    public async Task TheTokenConfirmsToo(string account)
    {
        await SubscribeAsync(_topicSns);
        var token = (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("Token").GetString()!;

        using var sns = Sns(Root(account));
        var subscription = (await sns.ConfirmSubscriptionAsync(new ConfirmSubscriptionRequest(Topic, token, "true"))).SubscriptionArn;

        var attributes = (await _topicSns.GetSubscriptionAttributesAsync(subscription)).Attributes;
        attributes["PendingConfirmation"].ShouldBe("false");
        attributes["ConfirmationWasAuthenticated"].ShouldBe("true");
        attributes["Owner"].ShouldBe(TopicAccount);
    }

    [Test]
    public async Task SubscribingAPendingQueueAgainSendsTheTokenAgain()
    {
        await SubscribeAsync(_topicSns);
        var first = (await ReceiveAsync()).ShouldHaveSingleItem();

        await SubscribeAsync(_topicSns);

        (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("Token").GetString().ShouldBe(first.GetProperty("Token").GetString());
        (await ListAsync(_topicSns)).ShouldHaveSingleItem();
    }

    [Test]
    public async Task TheQueuesOwnerNeedNotConfirmWhatAnotherAccountLeftPending()
    {
        await AllowSubscribeAsync(QueueAccount);
        await SubscribeAsync(_topicSns);
        var token = (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("Token").GetString()!;

        var subscription = await SubscribeAsync(_queueSns);
        await _topicSns.PublishAsync(Topic, "hello");

        (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("Message").GetString().ShouldBe("hello");
        var listed = (await ListAsync(_topicSns)).ShouldHaveSingleItem();
        listed.SubscriptionArn.ShouldBe(subscription);
        listed.Owner.ShouldBe(QueueAccount);
        await Should.ThrowAsync<InvalidParameterException>(() => _topicSns.ConfirmSubscriptionAsync(Topic, token));
    }

    [Test]
    public async Task OnlyTheAccountThatSubscribedSeesAndChangesTheSubscription()
    {
        await AllowSubscribeAsync(QueueAccount);
        var subscription = await SubscribeAsync(_queueSns);

        await _queueSns.SetSubscriptionAttributesAsync(subscription, "RawMessageDelivery", "true");
        var attributes = (await _queueSns.GetSubscriptionAttributesAsync(subscription)).Attributes;
        var read = await Should.ThrowAsync<AuthorizationErrorException>(() => _topicSns.GetSubscriptionAttributesAsync(subscription));
        await Should.ThrowAsync<AuthorizationErrorException>(() => _topicSns.SetSubscriptionAttributesAsync(subscription, "RawMessageDelivery", "false"));

        read.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        attributes["Owner"].ShouldBe(QueueAccount);
        attributes["SubscriptionPrincipal"].ShouldBe($"arn:aws:iam::{QueueAccount}:root");
        attributes["TopicArn"].ShouldBe(Topic);
        attributes["ConfirmationWasAuthenticated"].ShouldBe("true");
        attributes["RawMessageDelivery"].ShouldBe("true");
        (await _queueSns.ListSubscriptionsAsync()).Subscriptions.ShouldHaveSingleItem().SubscriptionArn.ShouldBe(subscription);
        ((await _topicSns.ListSubscriptionsAsync()).Subscriptions ?? []).ShouldBeEmpty();
        (await ListAsync(_topicSns)).ShouldHaveSingleItem().SubscriptionArn.ShouldBe(subscription);
    }

    [Test]
    public async Task ATopicListsItsSubscriptionsForAnAccountItsPolicyAdmits()
    {
        await Should.ThrowAsync<AuthorizationErrorException>(() => ListAsync(_queueSns));

        await AllowAsync(QueueAccount, "sns:ListSubscriptionsByTopic", "sns:Subscribe");
        await SubscribeAsync(_queueSns);

        (await ListAsync(_queueSns)).ShouldHaveSingleItem().Endpoint.ShouldBe(Queue);
    }

    [Test]
    public async Task TheOwnerUnsubscribesWithoutCeremony()
    {
        await AllowSubscribeAsync(QueueAccount);
        var first = await SubscribeAsync(_queueSns);

        await _queueSns.UnsubscribeAsync(first);
        await _topicSns.PublishAsync(Topic, "missed");

        (await ReceiveAsync()).ShouldBeEmpty();
        (await ListAsync(_topicSns)).ShouldBeEmpty();
        ((await _queueSns.ListSubscriptionsAsync()).Subscriptions ?? []).ShouldBeEmpty();
        (await SubscribeAsync(_queueSns)).ShouldNotBe(first);
    }

    [Test]
    public async Task ASubscriptionTheTopicsOwnerUnsubscribesIsDeletedUntilItsTokenRestoresIt()
    {
        await AllowSubscribeAsync(QueueAccount);
        var subscription = await SubscribeAsync(_queueSns);

        await _topicSns.UnsubscribeAsync(subscription);

        var farewell = (await ReceiveAsync()).ShouldHaveSingleItem();
        farewell.GetProperty("Type").GetString().ShouldBe("UnsubscribeConfirmation");
        farewell.GetProperty("Message").GetString().ShouldBe(
            $"You have chosen to deactivate subscription {subscription}.\nTo cancel this operation and restore the subscription, visit the SubscribeURL included in this message.");
        (await ListAsync(_topicSns)).ShouldHaveSingleItem().SubscriptionArn.ShouldBe("Deleted");
        (await _queueSns.ListSubscriptionsAsync()).Subscriptions.ShouldHaveSingleItem().SubscriptionArn.ShouldBe("Deleted");
        var counts = (await _topicSns.GetTopicAttributesAsync(Topic)).Attributes;
        (counts["SubscriptionsConfirmed"], counts["SubscriptionsDeleted"]).ShouldBe(("0", "1"));

        // Its owner can't subscribe the queue again meanwhile.
        await SubscribeAsync(_queueSns);
        await _topicSns.PublishAsync(Topic, "missed");
        (await ReceiveAsync()).ShouldBeEmpty();

        (await VisitAsync(farewell.GetProperty("SubscribeURL"))).Status.ShouldBe(HttpStatusCode.OK);
        await _topicSns.PublishAsync(Topic, "hello");

        (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("Message").GetString().ShouldBe("hello");
        (await ListAsync(_topicSns)).ShouldHaveSingleItem().SubscriptionArn.ShouldBe(subscription);
        (await _queueSns.GetSubscriptionAttributesAsync(subscription)).Attributes["Owner"].ShouldBe(QueueAccount);
    }

    [Test]
    public async Task AnUnsubscribeLinkDoesNotWorkForASubscriptionTheQueuesOwnerMade()
    {
        await AllowSubscribeAsync(QueueAccount);
        var subscription = await SubscribeAsync(_queueSns);
        await _topicSns.PublishAsync(Topic, "hello");
        var link = (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("UnsubscribeURL");

        var (status, body) = await VisitAsync(link);
        using var stranger = Sns(Root(Unknown));
        var refused = await Should.ThrowAsync<AuthorizationErrorException>(() => stranger.UnsubscribeAsync(subscription));

        status.ShouldBe(HttpStatusCode.Forbidden);
        body.ShouldContain("<Code>AuthorizationError</Code>");
        body.ShouldContain("This subscription may only be deleted by an authorized user.");
        refused.Message.ShouldBe("This subscription may only be deleted by an authorized user.");
        (await ListAsync(_topicSns)).ShouldHaveSingleItem().SubscriptionArn.ShouldBe(subscription);
    }

    [Test]
    public async Task AnUnsubscribeLinkWorksForASubscriptionConfirmedByLink()
    {
        await SubscribeAsync(_topicSns);
        await VisitAsync((await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("SubscribeURL"));
        await _topicSns.PublishAsync(Topic, "hello");
        var link = (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("UnsubscribeURL");

        (await VisitAsync(link)).Status.ShouldBe(HttpStatusCode.OK);

        (await ListAsync(_topicSns)).ShouldHaveSingleItem().SubscriptionArn.ShouldBe("Deleted");
        (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("Type").GetString().ShouldBe("UnsubscribeConfirmation");
    }

    [Test]
    public async Task AnUnsignedConfirmationCannotAskForAuthenticationOnUnsubscribe()
    {
        await SubscribeAsync(_topicSns);
        var link = (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("SubscribeURL").GetString();

        var (status, body) = await VisitAsync(link + "&AuthenticateOnUnsubscribe=true");

        status.ShouldBe(HttpStatusCode.Forbidden);
        body.ShouldContain("<Code>MissingAuthenticationToken</Code>");
        Registry.DefaultCloud.UsageTracker.Operations[^1].Authorization.ShouldBe(ApiAuthorization.Refused);

        (await ListAsync(_topicSns)).ShouldHaveSingleItem().SubscriptionArn.ShouldBe("PendingConfirmation");
    }

    [Test]
    public async Task AQueueWhosePolicyDoesNotAdmitTheTopicGetsNothing()
    {
        await AllowSubscribeAsync(QueueAccount);
        await SubscribeAsync(_queueSns);
        using var sqs = Sqs(QueueAccount);
        await sqs.SetQueueAttributesAsync(_inbox, new() { ["Policy"] = AllowTopic(Queue, $"arn:aws:sns:us-east-1:{TopicAccount}:other") });
        await _topicSns.PublishAsync(Topic, "refused");
        await sqs.SetQueueAttributesAsync(_inbox, new() { ["Policy"] = "" });
        await _topicSns.PublishAsync(Topic, "refused too");

        (await ReceiveAsync()).ShouldBeEmpty();

        // The queue's account has the policy to put right, so it has the record.
        var entry = Registry.GetOrCreate(QueueAccount).IamAudit.Entries.ShouldHaveSingleItem();
        entry.Resource.ShouldBe(Queue);
        entry.Action.ShouldBe("sqs:SendMessage");
        Registry.GetOrCreate(TopicAccount).IamAudit.Entries.ShouldBeEmpty();
    }

    [Test]
    public async Task ASubscriptionsDeadLetterQueueIsInTheAccountThatOwnsIt()
    {
        const string deadLetters = $"arn:aws:sqs:us-east-1:{QueueAccount}:dead";
        var dead = await CreateQueueAsync("dead", AllowTopic(deadLetters));
        await AllowSubscribeAsync(QueueAccount);
        await _queueSns.SubscribeAsync(new SubscribeRequest(Topic, "sqs", Queue)
        {
            Attributes = new() { ["RedrivePolicy"] = $$"""{"deadLetterTargetArn":"{{deadLetters}}"}""" },
        });
        using var sqs = Sqs(QueueAccount);
        await sqs.DeleteQueueAsync(_inbox);

        await _topicSns.PublishAsync(Topic, "hello");

        (await ReceiveAsync(dead)).ShouldHaveSingleItem().GetProperty("Message").GetString().ShouldBe("hello");
    }

    [Test]
    [Arguments(TopicAccount, 1)]
    [Arguments(QueueAccount, 0)]
    public async Task TheDeadLetterQueueIsNotLookedUpInTheAccountOfTheQueue(string deadLetterAccount, int expected)
    {
        var deadLetters = $"arn:aws:sqs:us-east-1:{deadLetterAccount}:dead";
        using var sqs = Sqs(deadLetterAccount);
        var dead = (await sqs.CreateQueueAsync(new CreateQueueRequest("dead") { Attributes = new() { ["Policy"] = AllowTopic(deadLetters) } })).QueueUrl;
        await _topicSns.SubscribeAsync(new SubscribeRequest(Topic, "sqs", Queue)
        {
            Attributes = new() { ["RedrivePolicy"] = $$"""{"deadLetterTargetArn":"{{deadLetters}}"}""" },
        });
        await VisitAsync((await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("SubscribeURL"));
        using var queueSqs = Sqs(QueueAccount);
        await queueSqs.DeleteQueueAsync(_inbox);

        await _topicSns.PublishAsync(Topic, "hello");

        ((await sqs.ReceiveMessageAsync(dead)).Messages ?? []).Count.ShouldBe(expected);
    }

    [Test]
    public async Task AFifoTopicDeliversToAFifoQueueOfAnotherAccount()
    {
        const string topic = Topic + ".fifo";
        const string queue = Queue + ".fifo";
        await _topicSns.CreateTopicAsync(new CreateTopicRequest("news.fifo") { Attributes = new() { ["FifoTopic"] = "true" } });
        var inbox = await CreateQueueAsync("inbox.fifo", AllowTopic(queue, topic), fifo: true);
        await _topicSns.SubscribeAsync(topic, "sqs", queue);
        await VisitAsync((await ReceiveAsync(inbox)).ShouldHaveSingleItem().GetProperty("SubscribeURL"));

        foreach (var message in new[] { "one", "two" })
        {
            await _topicSns.PublishAsync(new PublishRequest(topic, message) { MessageGroupId = "g", MessageDeduplicationId = message });
        }

        (await ReceiveAsync(inbox)).Select(m => m.GetProperty("Message").GetString()).ShouldBe(["one", "two"]);
    }

    [Test]
    public async Task TheLinksWorkInEveryRegion()
    {
        const string topic = $"arn:aws:sns:eu-west-1:{TopicAccount}:nouvelles";
        using var sns = Sns(Root(TopicAccount), "eu-west-1");
        await sns.CreateTopicAsync("nouvelles");
        var queue = await CreateQueueAsync("any", AllowTopic($"arn:aws:sqs:us-east-1:{QueueAccount}:any", topic));
        await sns.SubscribeAsync(topic, "sqs", $"arn:aws:sqs:us-east-1:{QueueAccount}:any");

        (await VisitAsync((await ReceiveAsync(queue)).ShouldHaveSingleItem().GetProperty("SubscribeURL"))).Status.ShouldBe(HttpStatusCode.OK);
        await sns.PublishAsync(topic, "hello");

        var notification = (await ReceiveAsync(queue)).ShouldHaveSingleItem();
        notification.GetProperty("Message").GetString().ShouldBe("hello");
        (await VisitAsync(notification.GetProperty("UnsubscribeURL"))).Status.ShouldBe(HttpStatusCode.OK);
        (await sns.ListSubscriptionsByTopicAsync(topic)).Subscriptions.ShouldHaveSingleItem().SubscriptionArn.ShouldBe("Deleted");
    }

    [Test]
    public async Task AnAccountTheServerDoesNotHaveIsNotCreatedForBeingNamed()
    {
        var accounts = Registry.AccountIds;

        (await _topicSns.SubscribeAsync(Topic, "sqs", $"arn:aws:sqs:us-east-1:{Unknown}:inbox")).SubscriptionArn.ShouldBe("pending confirmation");
        var refused = await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(
            () => _topicSns.SubscribeAsync($"arn:aws:sns:us-east-1:{Unknown}:news", "sqs", Queue));
        await _topicSns.PublishAsync(Topic, "hello");

        refused.ErrorCode.ShouldBe("InvalidClientTokenId");
        foreach (var query in new[]
        {
            $"Action=ConfirmSubscription&TopicArn=arn:aws:sns:us-east-1:{Unknown}:news&Token=t",
            $"Action=Unsubscribe&SubscriptionArn=arn:aws:sns:us-east-1:{Unknown}:news:{Guid.NewGuid()}",
            $"Action=GetSubscriptionAttributes&SubscriptionArn=arn:aws:sns:us-east-1:{Unknown}:news:{Guid.NewGuid()}",
            $"Action=ListSubscriptionsByTopic&TopicArn=arn:aws:sns:us-east-1:{Unknown}:news",
        })
        {
            (await VisitAsync($"{Url}/?{query}")).Status.ShouldBe(HttpStatusCode.Forbidden);
        }

        Registry.AccountIds.ShouldBe(accounts);
    }

    [Test]
    public async Task DeletingATopicDeletesOtherAccountsSubscriptionsToIt()
    {
        await AllowSubscribeAsync(QueueAccount);
        var subscription = await SubscribeAsync(_queueSns);

        await _topicSns.DeleteTopicAsync(Topic);

        ((await _queueSns.ListSubscriptionsAsync()).Subscriptions ?? []).ShouldBeEmpty();
        await Should.ThrowAsync<NotFoundException>(() => _queueSns.GetSubscriptionAttributesAsync(subscription));
    }

    [Test]
    public async Task TheDashboardShowsTheSubscriptionInBothAccounts()
    {
        await AllowSubscribeAsync(QueueAccount);
        var subscription = await SubscribeAsync(_queueSns);

        foreach (var account in new[] { TopicAccount, QueueAccount })
        {
            Dashboard(account).Subscriptions.ShouldHaveSingleItem().SubscriptionArn.ShouldBe(subscription);
        }

        Dashboard(Unknown).Subscriptions.ShouldBeEmpty();
    }

    [Test]
    public async Task TheDashboardShowsASubscriptionTheTopicsOwnerMadeInTheQueuesAccount()
    {
        const string topic = $"arn:aws:sns:eu-west-1:{TopicAccount}:nouvelles";
        using var sns = Sns(Root(TopicAccount), "eu-west-1");
        await sns.CreateTopicAsync("nouvelles");
        await sns.SubscribeAsync(topic, "sqs", Queue);

        Dashboard(QueueAccount).Regions.ShouldBe(["eu-west-1", "us-east-1"]);
        Dashboard(QueueAccount).Subscriptions.ShouldBeEmpty();
        Dashboard(QueueAccount, "eu-west-1").Subscriptions.ShouldHaveSingleItem().TopicArn.ShouldBe(topic);
    }

    /// <summary>Without its region, which only an <c>UnsubscribeURL</c> can do without.</summary>
    [Test]
    public async Task AnUnsignedRequestReadsNoSubscriptionOfAnotherRegion()
    {
        const string account = "000000000000";
        using var sns = Sns(Root(account), "eu-west-1");
        var topic = (await sns.CreateTopicAsync("nouvelles")).TopicArn;
        var subscription = (await sns.SubscribeAsync(topic, "sqs", $"arn:aws:sqs:eu-west-1:{account}:q")).SubscriptionArn;

        (await VisitAsync($"{Url}/?Action=GetSubscriptionAttributes&SubscriptionArn={subscription}")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task AUsersPolicyMayBeForTheResourcesOfTheTopicsAccount()
    {
        await AllowSubscribeAsync(QueueAccount);
        using var sns = Sns(await UserAsync("scoped", "sns:*", $$"""{"StringEquals":{"aws:ResourceAccount":"{{TopicAccount}}"} }"""));

        var subscription = await SubscribeAsync(sns);
        await sns.GetSubscriptionAttributesAsync(subscription);
        await sns.SetSubscriptionAttributesAsync(subscription, "RawMessageDelivery", "true");
        await sns.UnsubscribeAsync(subscription);
        await SubscribeAsync(_topicSns);
        var token = (await ReceiveAsync()).ShouldHaveSingleItem().GetProperty("Token").GetString();

        (await sns.ConfirmSubscriptionAsync(Topic, token)).SubscriptionArn.ShouldStartWith(Topic);
    }

    private DashboardApi.CloudState Dashboard(string account, string? region = null) =>
        DashboardApi.GetState(Registry, account, region).ShouldBeOfType<JsonHttpResult<DashboardApi.CloudState>>().Value!;

    private static async Task<string> SubscribeAsync(AmazonSimpleNotificationServiceClient sns) => (await sns.SubscribeAsync(Topic, "sqs", Queue)).SubscriptionArn;

    private static async Task<List<Subscription>> ListAsync(AmazonSimpleNotificationServiceClient sns) =>
        (await sns.ListSubscriptionsByTopicAsync(Topic)).Subscriptions ?? [];

    private Task AllowSubscribeAsync(string account) => AllowAsync(account, "sns:Subscribe");

    /// <summary>The topic policy AWS documents for letting another account subscribe.</summary>
    private async Task AllowAsync(string account, params string[] actions) => await _topicSns.SetTopicAttributesAsync(Topic, "Policy",
        $$"""{"Statement":[{"Effect":"Allow","Principal":{"AWS":"{{account}}"},"Action":{{JsonSerializer.Serialize(actions)}},"Resource":"{{Topic}}"}]}""");

    /// <summary>The queue policy AWS documents for letting another account's topic deliver.</summary>
    private static string AllowTopic(string queue, string topic = Topic) =>
        $$"""{"Statement":[{"Sid":"Stmt1234","Effect":"Allow","Principal":"*","Action":"sqs:SendMessage","Resource":"{{queue}}","Condition":{"ArnEquals":{"aws:SourceArn":"{{topic}}"} } }]}""";

    private async Task<string> CreateQueueAsync(string name, string policy, bool fifo = false)
    {
        using var sqs = Sqs(QueueAccount);
        var request = new CreateQueueRequest(name) { Attributes = new() { ["Policy"] = policy } };
        if (fifo)
        {
            request.Attributes["FifoQueue"] = "true";
        }

        return (await sqs.CreateQueueAsync(request)).QueueUrl;
    }

    /// <summary>Takes what the queue has, by default the one subscribed.</summary>
    private async Task<List<JsonElement>> ReceiveAsync(string? queue = null)
    {
        using var sqs = Sqs(QueueAccount);
        var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest(queue ?? _inbox) { MaxNumberOfMessages = 10 })).Messages ?? [];
        foreach (var message in messages)
        {
            await sqs.DeleteMessageAsync(queue ?? _inbox, message.ReceiptHandle);
        }

        return messages.ConvertAll(message => JsonSerializer.Deserialize<JsonElement>(message.Body));
    }

    private static Task<(HttpStatusCode Status, string Body)> VisitAsync(JsonElement url) => VisitAsync(url.GetString()!);

    /// <summary>Follows a link from a message, as a browser would: unsigned.</summary>
    private static async Task<(HttpStatusCode Status, string Body)> VisitAsync(string url)
    {
        using var http = new HttpClient();
        using var response = await http.GetAsync(new Uri(url));
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
