'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { api, ApiError, formatDate, statusLabel, type AccessLevel, type AccessRequest, type Application, type Environment, type Status, type User } from './api';
import { Icon } from './icons';

type View = 'new' | 'mine' | 'inbox' | 'all';
type IconName = React.ComponentProps<typeof Icon>['name'];
const navigation: { id: View; label: string; icon: IconName }[] = [
  { id: 'new', label: 'Request access', icon: 'plus' },
  { id: 'mine', label: 'My requests', icon: 'list' },
  { id: 'inbox', label: 'Approval inbox', icon: 'inbox' },
  { id: 'all', label: 'Audit overview', icon: 'shield' },
];
const message = (error: unknown) => error instanceof ApiError ? error.message : 'Unable to reach the API. Check that the local service is running and try again.';

function Badge({ status }: { status: Status }) {
  return <span className={`status status-${status}`}><span className="status-dot" />{statusLabel[status]}</span>;
}

export default function Workspace() {
  const [users, setUsers] = useState<User[]>([]);
  const [apps, setApps] = useState<Application[]>([]);
  const [userId, setUserId] = useState(1);
  const [view, setView] = useState<View>('new');
  const [bootError, setBootError] = useState('');
  const [bootTick, setBootTick] = useState(0);
  const [lists, setLists] = useState<Record<string, AccessRequest[]>>({});
  const [listError, setListError] = useState('');
  const [listLoading, setListLoading] = useState(true);
  const [refresh, setRefresh] = useState(0);
  const [selected, setSelected] = useState<string | null>(null);
  const [detail, setDetail] = useState<AccessRequest | null>(null);
  const [detailError, setDetailError] = useState('');
  const [decisionNotice, setDecisionNotice] = useState('');
  const [detailTick, setDetailTick] = useState(0);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  const closeRef = useRef<HTMLButtonElement>(null);
  const user = users.find(u => u.id === userId);

  useEffect(() => {
    const controller = new AbortController();
    setBootError('');
    Promise.all([api<User[]>('/api/demo/users', undefined, undefined, controller.signal),
      api<Application[]>('/api/applications', 'alice@example.local', undefined, controller.signal)])
      .then(([u, a]) => { setUsers(u); setApps(a); })
      .catch(e => { if (!controller.signal.aborted) setBootError(message(e)); });
    return () => controller.abort();
  }, [bootTick]);

  useEffect(() => {
    if (!user) return;
    const controller = new AbortController();
    setLists({}); setListLoading(true); setListError('');
    const scopes = user.isAuditor ? ['mine', 'inbox', 'all'] : ['mine', 'inbox'];
    Promise.all(scopes.map(async scope => [scope, await api<AccessRequest[]>(`/api/requests?scope=${scope}`, user.email, undefined, controller.signal)] as const))
      .then(entries => setLists(Object.fromEntries(entries)))
      .catch(e => { if (!controller.signal.aborted) setListError(message(e)); })
      .finally(() => { if (!controller.signal.aborted) setListLoading(false); });
    return () => controller.abort();
  }, [user, refresh]);

  useEffect(() => {
    if (!selected || !user) return;
    const controller = new AbortController();
    setDetail(null); setDetailError('');
    api<AccessRequest>(`/api/requests/${selected}`, user.email, undefined, controller.signal)
      .then(setDetail).catch(e => { if (!controller.signal.aborted) setDetailError(message(e)); });
    return () => controller.abort();
  }, [selected, user, detailTick]);

  useEffect(() => {
    if (!selected) return;
    closeRef.current?.focus();
    const onKey = (event: KeyboardEvent) => { if (event.key === 'Escape' && !busy) setSelected(null); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [selected, busy]);

  function switchUser(id: number) {
    setUserId(id); setSelected(null); setDetail(null); setNotice(''); setReason('');
    if (view === 'all') setView('mine');
  }
  function navigate(next: View) { setView(next); setNotice(''); setSelected(null); }
  const onCreated = useCallback(() => { setView('mine'); setRefresh(n => n + 1); setNotice('Request submitted successfully.'); }, []);

  async function decide(approve: boolean) {
    if (!detail || !user || busy) return;
    if (!approve && !reason.trim()) { setDetailError('Enter a reason to reject this request.'); return; }
    setBusy(true); setDetailError('');
    try {
      await api<AccessRequest>(`/api/requests/${detail.id}/${approve ? 'approve' : 'reject'}`, user.email,
        { version: detail.version, reason: approve ? null : reason.trim() });
      setSelected(null); setReason(''); setRefresh(n => n + 1); setNotice(approve ? 'Approval recorded.' : 'Rejection recorded.');
    } catch (e) {
      if (e instanceof ApiError && e.status === 409) {
        setDecisionNotice('This request changed. Review the latest details before deciding.');
        setDetailTick(n => n + 1); setRefresh(n => n + 1);
      } else setDetailError(message(e));
    } finally { setBusy(false); }
  }

  const canDecide = detail && user && ((detail.status === 'PendingManager' && detail.manager === user.name) ||
    (detail.status === 'PendingOwner' && detail.owner === user.name)) && detail.requester !== user.name;
  const viewInfo: Record<Exclude<View, 'new'>, { title: string; description: string }> = {
    mine: { title: 'My requests', description: 'Track the status and history of your access requests.' },
    inbox: { title: 'Approval inbox', description: 'Review requests currently assigned to you.' },
    all: { title: 'Audit overview', description: 'Review all requests and their recorded decisions.' },
  };

  return <div className="shell">
    <aside className="sidebar">
      <div className="brand"><span className="brand-mark"><Icon name="grid" /></span><div><strong>Access Hub</strong><small>Enterprise workspace</small></div></div>
      <div className="nav-label">WORKSPACE</div>
      <nav aria-label="Workspace navigation">{navigation.filter(item => item.id !== 'all' || user?.isAuditor).map(item =>
        <button key={item.id} className={`nav-item ${view === item.id ? 'active' : ''}`} disabled={busy} onClick={() => navigate(item.id)} aria-current={view === item.id ? 'page' : undefined}>
          <Icon name={item.icon} /><span>{item.label}</span>{item.id === 'inbox' && !!lists.inbox?.length && <b className="nav-count">{lists.inbox.length}</b>}
        </button>)}</nav>
      <div className="sidebar-bottom"><span className="sidebar-shield"><Icon name="shield" /></span><div><strong>Policy v1</strong><small>Access governance</small></div></div>
    </aside>
    <div className="main-area">
      <header className="topbar"><div className="breadcrumb"><Icon name="layers" /><span>Workspace</span><span className="slash">/</span><strong>Access management</strong></div>
        <div className="identity"><span className="avatar">{user?.name[0] ?? '?'}</span><div className="identity-select"><label htmlFor="user">Demo identity</label>
          <select id="user" value={userId} disabled={!users.length || busy} onChange={e => switchUser(Number(e.target.value))}>{users.map(u => <option key={u.id} value={u.id}>{u.name}</option>)}</select><Icon name="chevron" /></div></div>
      </header>
      <main className="content">
        {bootError ? <div className="alert error" role="alert">{bootError} <button onClick={() => setBootTick(n => n + 1)}>Retry</button></div> : !user || !apps.length ? <div className="empty" role="status">Loading workspace…</div> : <>
          {notice && <div className="alert" role="status">{notice}<button aria-label="Dismiss notification" onClick={() => setNotice('')}><Icon name="close" /></button></div>}
          {view === 'new' ? <NewRequest key={user.id} user={user} users={users} apps={apps} onCreated={onCreated} onSubmitting={setBusy} /> : <>
            <div className="page-heading"><div className="eyebrow">ACCESS MANAGEMENT</div><h1>{viewInfo[view].title}</h1><p>{viewInfo[view].description}</p></div>
            <section className="panel list-panel"><div className="panel-heading"><div><h2>{viewInfo[view].title}</h2><p>{view === 'inbox' ? 'Pending decisions' : 'Request records'}</p></div>
              {view === 'mine' && <button className="secondary" onClick={() => navigate('new')}><Icon name="plus" /> New request</button>}</div>
              {listLoading ? <div className="empty" role="status">Loading requests…</div> : listError ? <div className="alert error" role="alert">{listError} <button onClick={() => setRefresh(n => n + 1)}>Retry</button></div> :
                !lists[view]?.length ? <div className="empty"><span className="empty-icon"><Icon name={view === 'inbox' ? 'inbox' : 'file'} /></span><h3>No {view === 'inbox' ? 'pending approvals' : 'requests'} yet</h3><p>{view === 'inbox' ? 'Assigned requests will appear here when they need your decision.' : 'Request records will appear here after submission.'}</p></div> :
                <div className="table-wrap"><table><thead><tr><th>Application</th><th>Requester</th><th>Access</th><th>Status</th><th>Submitted</th><th><span className="sr-only">Details</span></th></tr></thead>
                  <tbody>{lists[view].map(r => <tr key={r.id}><td><strong>{r.application}</strong><small>{r.environment}</small></td><td>{r.requester}</td><td>{r.accessLevel}</td><td><Badge status={r.status} /></td><td>{formatDate(r.createdAt)}</td>
                    <td><button className="text-button" onClick={() => { setReason(''); setDetailError(''); setDecisionNotice(''); setSelected(r.id); }}>View <Icon name="arrow" /></button></td></tr>)}</tbody></table></div>}
            </section>
          </>}
        </>}
      </main>
    </div>
    {selected && <div className="overlay" onMouseDown={e => { if (e.target === e.currentTarget && !busy) setSelected(null); }}>
      <section className="dialog" role="dialog" aria-modal="true" aria-labelledby="detail-title">
        <div className="dialog-top"><div><div className="eyebrow">REQUEST DETAILS</div><h2 id="detail-title">{detail?.application ?? 'Request details'}</h2></div>
          <button ref={closeRef} className="icon-button" aria-label="Close details" disabled={busy} onClick={() => setSelected(null)}><Icon name="close" /></button></div>
        {detailError && <div className="alert error" role="alert">{detailError}</div>}
        {decisionNotice && <div className="alert" role="status">{decisionNotice}</div>}
        {!detail ? !detailError && <p role="status">Loading details…</p> : <>
          <Badge status={detail.status} />
          <dl className="detail-grid"><div><dt>Requester</dt><dd>{detail.requester}</dd></div><div><dt>Manager</dt><dd>{detail.manager}</dd></div>
            <div><dt>Environment</dt><dd>{detail.environment}</dd></div><div><dt>Access level</dt><dd>{detail.accessLevel}</dd></div>
            <div><dt>System owner</dt><dd>{detail.owner}</dd></div><div><dt>Policy</dt><dd>{detail.policyVersion}</dd></div></dl>
          <h3>Justification</h3><p className="justification">{detail.justification}</p>
          <h3>Audit timeline</h3><ol className="audit-list">{detail.events.map((event, i) => <li key={i}><strong>{event.action} · {event.actor}</strong><small>{formatDate(event.occurredAt)} · {statusLabel[event.toStatus]}</small>{event.reason && <p>{event.reason}</p>}</li>)}</ol>
          {canDecide && <div className="decision"><label htmlFor="reason">Rejection reason <span>Required to reject</span></label>
            <textarea id="reason" maxLength={1000} value={reason} onChange={e => setReason(e.target.value)} placeholder="Explain the decision…" />
            <div className="decision-actions"><button className="secondary danger" disabled={busy} onClick={() => decide(false)}>Reject</button><button className="primary" disabled={busy} onClick={() => decide(true)}>{busy ? 'Saving…' : 'Approve'} <Icon name="check" /></button></div></div>}
        </>}
      </section>
    </div>}
  </div>;
}

function NewRequest({ user, users, apps, onCreated, onSubmitting }: { user: User; users: User[]; apps: Application[]; onCreated: () => void; onSubmitting: (busy: boolean) => void }) {
  const [appId, setAppId] = useState(apps[0].id);
  const [environment, setEnvironment] = useState<Environment>('NonProduction');
  const [level, setLevel] = useState<AccessLevel>('Read');
  const [justification, setJustification] = useState('');
  const [error, setError] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const clientId = useRef<string | null>(null);
  const risk = environment === 'Production' || level === 'Admin';
  const app = apps.find(a => a.id === appId)!;
  const nameOf = (id: number | null) => users.find(u => u.id === id)?.name ?? 'Unassigned';
  function edited() { clientId.current = null; setError(''); }
  async function submit(event: React.FormEvent) {
    event.preventDefault();
    if (!justification.trim()) { setError('Enter a justification for this request.'); return; }
    clientId.current ??= crypto.randomUUID();
    setSubmitting(true); onSubmitting(true); setError('');
    try {
      await api<AccessRequest>('/api/requests', user.email, { clientRequestId: clientId.current, applicationId: appId,
        environment, accessLevel: level, justification: justification.trim() });
      onCreated();
    } catch (e) { setError(message(e)); }
    finally { setSubmitting(false); onSubmitting(false); }
  }
  return <>
    <div className="page-heading"><div className="eyebrow">ACCESS MANAGEMENT</div><h1>Request access</h1><p>Submit an application access request for review.</p></div>
    <div className="request-layout"><section className="panel form-panel"><div className="panel-heading"><span className="heading-icon"><Icon name="file" /></span><div><h2>New access request</h2><p>Provide the details for your request.</p></div></div>
      <form onSubmit={submit}><fieldset disabled={submitting}>
        <div className="field"><label htmlFor="application">Application <span className="required">*</span></label>
          <div className="select-wrap"><select id="application" value={appId} onChange={e => { edited(); setAppId(Number(e.target.value)); }}>{apps.map(a => <option key={a.id} value={a.id}>{a.name}</option>)}</select><Icon name="chevron" /></div></div>
        <div className="field"><label>Environment <span className="required">*</span></label><div className="choices" role="group" aria-label="Environment">
          {(['NonProduction', 'Production'] as const).map(v => <button type="button" key={v} aria-pressed={environment === v} className={environment === v ? 'chosen' : ''} onClick={() => { edited(); setEnvironment(v); }}><span className="radio-dot" />{v === 'NonProduction' ? 'Non-production' : 'Production'}</button>)}</div></div>
        <div className="field"><label>Access level <span className="required">*</span></label><div className="choices" role="group" aria-label="Access level">
          {(['Read', 'Admin'] as const).map(v => <button type="button" key={v} aria-pressed={level === v} className={level === v ? 'chosen' : ''} onClick={() => { edited(); setLevel(v); }}><span className="radio-dot" />{v}</button>)}</div></div>
        <div className="field"><label htmlFor="justification">Business justification <span className="required">*</span></label>
          <textarea id="justification" required maxLength={2000} value={justification} onChange={e => { edited(); setJustification(e.target.value); }} placeholder="Describe why you need this access…" />
          <div className="field-help"><span>Include the business purpose for this access.</span><span>{justification.length}/2000</span></div></div>
        {error && <div className="alert error" role="alert">{error}</div>}
        {user.managerId === null && <div className="alert error">This identity has no assigned manager and cannot submit requests.</div>}
        {risk && app.ownerId === user.id && <div className="alert error">High-risk requests need an owner other than the requester.</div>}
        <div className="form-footer"><span><Icon name="lock" /> Submitted as {user.name}</span><button className="primary" type="submit" disabled={submitting || user.managerId === null || (risk && app.ownerId === user.id)}>{submitting ? 'Submitting…' : 'Submit request'} <Icon name="arrow" /></button></div>
      </fieldset></form></section>
      <aside className="guidance"><section className="panel path-panel"><div className="side-title"><span className="heading-icon"><Icon name="layers" /></span><h2>Approval path</h2></div>
        <p className="side-intro">Your request follows these review steps.</p><ol className="path-list">
          <li><span className="step">1</span><div><strong>Request submitted</strong><small>{user.name} · Requester</small></div></li>
          <li><span className="step">2</span><div><strong>Manager review</strong><small>{nameOf(user.managerId)} · Required</small></div></li>
          <li className={!risk ? 'muted-step' : ''}><span className="step">3</span><div><strong>System owner review</strong><small>{risk ? `${nameOf(app.ownerId)} · Required` : 'For high-risk access'}</small></div></li>
        </ol><div className={`risk-note ${risk ? 'high' : ''}`}><Icon name="shield" /><span>{risk ? 'High-risk request · Owner review required' : 'Standard request · Manager review only'}</span></div>
      </section><section className="policy-note"><Icon name="lock" /><div><strong>Policy v1</strong><p>Production and Admin access require an additional system owner approval.</p></div></section></aside>
    </div>
  </>;
}
