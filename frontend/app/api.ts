export type Environment = 'NonProduction' | 'Production';
export type AccessLevel = 'Read' | 'Admin';
export type Status = 'PendingManager' | 'PendingOwner' | 'Approved' | 'Rejected';
export type User = { id: number; name: string; email: string; managerId: number | null; isAuditor: boolean };
export type Application = { id: number; name: string; ownerId: number };
export type Audit = { action: string; actor: string; fromStatus: Status | null; toStatus: Status; reason: string | null; occurredAt: string };
export type AccessRequest = {
  id: string; clientRequestId: string; requester: string; applicationId: number; application: string;
  manager: string; owner: string; environment: Environment; accessLevel: AccessLevel;
  justification: string; status: Status; policyVersion: string; version: number; isHighRisk: boolean;
  createdAt: string; events: Audit[];
};

export class ApiError extends Error {
  constructor(public status: number, message: string) { super(message); }
}

export async function api<T>(path: string, email?: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await fetch(`${process.env.NEXT_PUBLIC_API_URL ?? 'http://localhost:5080'}${path}`, {
    method: body === undefined ? 'GET' : 'POST',
    headers: { ...(email ? { 'X-Demo-User': email } : {}), ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
    body: body === undefined ? undefined : JSON.stringify(body), signal, cache: 'no-store',
  });
  if (!response.ok) {
    const problem = await response.json().catch(() => ({})) as { detail?: string; title?: string };
    throw new ApiError(response.status, problem.detail ?? problem.title ?? `Request failed (${response.status}).`);
  }
  return await response.json() as T;
}

export const statusLabel: Record<Status, string> = {
  PendingManager: 'Awaiting manager', PendingOwner: 'Awaiting owner', Approved: 'Approved', Rejected: 'Rejected',
};
export function formatDate(value: string) {
  return new Intl.DateTimeFormat('en', { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value));
}
