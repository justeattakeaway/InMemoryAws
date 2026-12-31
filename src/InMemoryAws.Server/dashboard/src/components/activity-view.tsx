import { useState } from "react";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import {
  Table,
  TableHeader,
  TableBody,
  TableHead,
  TableRow,
  TableCell,
} from "@/components/ui/table";
import { IamAuditView } from "@/components/iam-audit-view";
import type { CloudState, OperationInfo } from "@/types";
import { cn } from "@/lib/utils";
import { formatTime, simplifyArn } from "@/utils/format";

interface ActivityViewProps {
  state: CloudState;
  account: string | null;
}

export function ActivityView({ state, account }: ActivityViewProps) {
  const [view, setView] = useState<"calls" | "audit">("calls");

  return (
    <div className="flex h-[calc(100vh-48px)]">
      <div className="flex-1 flex flex-col overflow-hidden">
        <div className="flex gap-1 px-5 pt-3" role="tablist">
          <ViewTab active={view === "calls"} onClick={() => setView("calls")}>
            API calls
          </ViewTab>
          <ViewTab active={view === "audit"} onClick={() => setView("audit")}>
            IAM audit
            {state.iamAuditCount > 0 && (
              <span className="ml-0.5 opacity-60">({state.iamAuditCount})</span>
            )}
          </ViewTab>
        </div>
        {view === "calls" ? (
          <Calls state={state} />
        ) : (
          <IamAuditView state={state} account={account} />
        )}
      </div>
    </div>
  );
}

function ViewTab({
  active,
  ...props
}: { active: boolean } & React.ComponentProps<typeof Button>) {
  return (
    <Button
      variant={active ? "outline" : "ghost"}
      size="xs"
      role="tab"
      aria-selected={active}
      className={active ? "text-foreground" : ""}
      {...props}
    />
  );
}

function Calls({ state }: { state: CloudState }) {
  const [filter, setFilter] = useState("all");

  const ops = state.recentOperations || [];
  const services = [...new Set(ops.map((o) => o.service))].sort();
  // The service filtered by can drop out of the latest calls.
  const shown = services.includes(filter) ? filter : "all";
  const filtered = shown === "all" ? ops : ops.filter((o) => o.service === shown);

  return (
    <>
      <div className="flex items-center justify-between px-5 py-3 border-b border-border">
        <span className="text-xs text-muted-foreground">
          {filtered.length} operations
        </span>
        <div className="flex gap-1">
          {["all", ...services].map((f) => (
            <Button
              key={f}
              variant={shown === f ? "outline" : "ghost"}
              size="xs"
              className={shown === f ? "border-highlight text-foreground" : ""}
              onClick={() => setFilter(f)}
            >
              {f === "all" ? "All" : f.toUpperCase()}
            </Button>
          ))}
        </div>
      </div>

      <div className="flex-1 overflow-auto">
        {filtered.length === 0 ? (
          <div className="flex items-center justify-center h-[200px] text-sm text-muted-foreground">
            No API operations recorded yet.
          </div>
        ) : (
          <Table>
            <TableHeader className="sticky top-0 bg-card z-[1]">
              <TableRow>
                <TableHead className="w-[90px] text-[11px] uppercase tracking-wide">
                  Time
                </TableHead>
                <TableHead className="w-[50px] text-[11px] uppercase tracking-wide">
                  Service
                </TableHead>
                <TableHead className="w-[180px] text-[11px] uppercase tracking-wide">
                  Action
                </TableHead>
                <TableHead className="text-[11px] uppercase tracking-wide">
                  Resource
                </TableHead>
                <TableHead className="w-[180px] text-[11px] uppercase tracking-wide">
                  Caller
                </TableHead>
                <TableHead className="w-[220px] text-[11px] uppercase tracking-wide">
                  Result
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {filtered.map((op, idx) => (
                <TableRow key={idx}>
                  <TableCell className="font-mono text-[11px] text-muted-foreground whitespace-nowrap">
                    {formatTime(op.timestamp)}
                  </TableCell>
                  <TableCell>
                    <Badge
                      variant="outline"
                      className={cn(
                        "text-[10px] font-bold tracking-wide uppercase px-1.5 py-0 rounded",
                        serviceColors[op.service] ?? "text-muted-foreground"
                      )}
                    >
                      {op.service}
                    </Badge>
                  </TableCell>
                  <TableCell className="text-foreground font-medium text-xs">
                    {op.action}
                  </TableCell>
                  <TableCell
                    className="font-mono text-[11px] text-muted-foreground max-w-[300px] truncate"
                    title={op.resourceArn}
                  >
                    {simplifyArn(op.resourceArn)}
                  </TableCell>
                  <TableCell
                    className="font-mono text-[11px] text-muted-foreground max-w-[180px] truncate"
                    title={op.principal}
                  >
                    {simplifyArn(op.principal)}
                  </TableCell>
                  <TableCell>
                    <Result op={op} />
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </div>
    </>
  );
}

const serviceColors: Record<string, string> = {
  sqs: "border-sqs/40 bg-sqs/10 text-sqs",
  sns: "border-sns/40 bg-sns/10 text-sns",
  Dashboard: "border-highlight/40 bg-highlight/10 text-highlight",
};

/** How a call ended, and what IAM made of it when it wouldn't allow it. */
function Result({ op }: { op: OperationInfo }) {
  return (
    <span className="flex items-center gap-2 text-[11px] font-semibold">
      <span className={op.success ? "text-success" : "text-dlq"}>
        {op.success ? "\u2713" : `\u2717 ${op.errorCode ?? ""}`}
      </span>
      {op.authorization === "WouldBeRefused" && (
        <Badge
          variant="outline"
          className="text-[10px] px-1.5 py-0 rounded border-sns/40 bg-sns/10 text-sns"
          title={op.authorizationReason}
        >
          Strict would refuse
        </Badge>
      )}
      {op.authorization === "Refused" && (
        <Badge
          variant="outline"
          className="text-[10px] px-1.5 py-0 rounded border-dlq/40 bg-dlq/10 text-dlq"
          title={op.authorizationReason}
        >
          Refused by IAM
        </Badge>
      )}
    </span>
  );
}
