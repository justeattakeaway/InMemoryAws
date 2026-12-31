export interface CloudState {
  accounts: string[];
  currentAccount: string;
  regions: string[];
  currentRegion: string;
  queues: QueueInfo[];
  topics: TopicInfo[];
  subscriptions: SubscriptionInfo[];
  moveTasks: MoveTaskInfo[];
  recentOperations: OperationInfo[] | null;
  iamEnforcement: "Audit" | "Strict";
  iamAudit: IamAuditEntry[];
  iamAuditCount: number;
  iamAuditDropped: number;
}

/** Something IAM refused, or would if it were enforced. */
export interface IamAuditEntry {
  principal: string;
  action?: string;
  resource?: string;
  reason: string;
  count: number;
  firstSeen: string;
  lastSeen: string;
}

export interface MoveTaskInfo {
  taskHandle: string;
  sourceArn: string;
  destinationArn: string | null;
  status: string;
  approximateNumberOfMessagesMoved: number;
  approximateNumberOfMessagesToMove: number;
}

export interface QueueInfo {
  name: string;
  arn: string;
  url: string;
  isFifo: boolean;
  messagesAvailable: number;
  messagesInFlight: number;
  visibilityTimeoutSeconds: number;
  hasDeadLetterQueue: boolean;
  deadLetterQueueName: string | null;
  maxReceiveCount: number | null;
}

export interface TopicInfo {
  name: string;
  arn: string;
}

export interface SubscriptionInfo {
  subscriptionArn: string;
  topicArn: string;
  endpoint: string;
  protocol: string;
  raw: boolean;
  filterPolicy: string | null;
}

export interface QueueMessages {
  queueName: string;
  pendingMessages: MessageInfo[];
  inFlightMessages: MessageInfo[];
}

export interface MessageInfo {
  messageId: string;
  body: string;
  inFlight: boolean;
  messageGroupId: string | null;
  attributes: Record<string, string> | null;
  messageAttributes: Record<string, string> | null;
}

export interface OperationInfo {
  service: string;
  action: string;
  resourceArn?: string;
  timestamp: string;
  success: boolean;
  errorCode?: string;
  principal?: string;
  authorization: "Allowed" | "WouldBeRefused" | "Refused";
  authorizationReason?: string;
}
