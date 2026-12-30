import { useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { api, useApi, type Criterion, type Delegation, type Job, type Me, type RequestDetail, type RequestRow, type RequestStep, type Role } from '../api';
import { WishDialog } from './Assets';
import { Initials } from '../Shell';
import { useI18n } from '../i18n';
import { useMoreFacts } from '../more';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, PersonPicker, Status, Tabs, today, useErrorText, useMessage, useMoney, useRoomy, useSend } from '../ui';
import { CompDialog, CorrectionDialog, OvertimeDialog, useDuration } from './Attendance';
import { Warnings } from './Swaps';
import { useShowPerson } from './PersonFields';
import { StatusDialog } from './EmployeePage';
import { ClaimSums } from './Expenses';
import { EncashDialog, LeaveDialog, useDays } from './Leave';
import { GoalLines } from './Goals';
import { PlanSteps, Results } from './Performance';
import { LoanDialog } from './Loans';
import { Components, RunSums } from './Payroll';
import { SettlementFacts, SettlementLines } from './Settlements';
import { SalaryDialog, SalaryListDialog, SalaryOutcome, SalaryTable } from './Salary';

export const typeNames = {
  'employee.transfer': 'Transfer', 'employee.promotion': 'Promotion', 'employee.managerchange': 'ManagerChange', 'employee.confirmation': 'Confirmation',
  'employee.probationextension': 'ProbationExtension', 'employee.separation': 'Separation', 'employee.profile': 'profileChange',
  'recruitment.requisition': 'requisition', 'recruitment.offer': 'offer',
  'leave.request': 'leave', 'leave.encashment': 'encashment', 'attendance.correction': 'correction', 'attendance.overtime': 'overtime', 'attendance.swap': 'swap.one', 'attendance.comp': 'freeday.dayOff',
  'pay.salary': 'salary', 'payroll.run': 'payroll', 'payroll.reversal': 'payroll.reversal', 'payroll.settlement': 'settle.one', 'payroll.extra': 'extra.one', 'loan.request': 'loan', 'travel.request': 'trip', 'expense.claim': 'expenseClaim',
  'performance.goals': 'goals', 'performance.results': 'reviewResults', 'performance.improvement': 'improvementPlan', 'training.content': 'lms.contentRequest', 'training.exam': 'lms.exam',
  'asset.request': 'asset.requestName', 'discipline.decision': 'comp.decision',
} as const;

export function Approvals({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const names = [
    ['inbox', t('needsDecision')], ['mine', t('myRequests')], ['decided', t('decidedByMe')],
    ...(me.roles.some((r: Role) => r === 'HrAdmin' || r === 'HrHead') ? [['open', t('allOpen')]] : []), ['away', t('standIns')],
  ] as ['inbox' | 'mine' | 'decided' | 'open' | 'away', string][];
  const tab = names.find(([key]) => key === params.get('tab'))?.[0] ?? 'inbox';
  const inbox = useApi<RequestRow[]>('/approvals/inbox', true, 60);
  return (
    <Page title={t('approvals')} note={inbox.data && t('decisionsWaiting', { n: inbox.data.length })}>
      <Tabs names={names} current={tab} onChange={(next) => setParams(next === 'inbox' ? {} : { tab: next }, { replace: true })} />
      {tab === 'away' ? <StandIns me={me} /> : <List key={tab} path={`/approvals/${tab}`} canDecide={tab === 'inbox'} />}
    </Page>
  );
}

function List({ path, canDecide }: { path: string; canDecide: boolean }) {
  const { t } = useI18n();
  const roomy = useRoomy(1280);
  const [params, setParams] = useSearchParams();
  const rows = useApi<RequestRow[]>(path);
  const [kind, setKind] = useState('');
  const shown = (rows.data ?? []).filter((r, _, all) => !all.some((x) => x.transactionType === kind) || r.transactionType === kind);
  const open = shown.find((r) => r.id === params.get('open')) ?? shown[0];
  const list = <Card><Loaded query={rows}>{(all) => <Requests rows={all} shown={shown} kind={kind} onKind={setKind} canDecide={canDecide} openId={roomy ? open?.id : undefined}
    onOpen={roomy ? (id) => setParams((p) => { p.set('open', id); return p; }, { replace: true }) : undefined} />}</Loaded></Card>;
  if (!roomy || !open) return list;
  return <div className="split">{list}<section aria-label={t('request')}><Opened key={open.id} id={open.id} /></section></div>;
}

function Opened({ id }: { id: string }) {
  const request = useApi<RequestDetail>(`/approvals/${id}`);
  return <Loaded query={request}>{(r) => <Request key={r.payloadHash} request={r} isInside />}</Loaded>;
}

/** What there is to decide, in one line. */
function useShort() {
  const { t, date, clock, language } = useI18n();
  const [days, duration] = [useDays(), useDuration()];
  return (row: RequestRow) => {
    if (!row.short) return '';
    const r = { transactionType: row.transactionType, payload: row.short } as Pick<RequestDetail, 'transactionType' | 'payload'> as RequestDetail;
    const parts = (() => {
      switch (r.transactionType) {
        case 'leave.request': return [(language === 'bn' && r.payload.leaveTypeBn) || r.payload.leaveType, r.payload.from === r.payload.to ? date(r.payload.from) : `${date(r.payload.from)} – ${date(r.payload.to)}`, days(r.payload.days), r.payload.alsoAway > 0 && t('alsoAway', { n: r.payload.alsoAway }), r.payload.reason];
        case 'leave.encashment': return [(language === 'bn' && r.payload.leaveTypeBn) || r.payload.leaveType, days(r.payload.days), r.payload.note];
        case 'attendance.correction': return [date(r.payload.date), `${clock(r.payload.in)} – ${clock(r.payload.out)}`, r.payload.reason];
        case 'attendance.overtime': return [date(r.payload.date), duration(r.payload.minutes), r.payload.reason];
        case 'attendance.comp': return [date(r.payload.date), t('freeday.earned') + ': ' + days(r.payload.days), r.payload.reason];
        case 'asset.request': return [(language === 'bn' && r.payload.categoryBn) || r.payload.category, r.payload.reason];
        default: return [];
      }
    })();
    return parts.filter(Boolean).join(' · ');
  };
}

function Requests({ rows, shown, kind, onKind, canDecide, openId, onOpen }: {
  rows: RequestRow[]; shown: RequestRow[]; kind: string; onKind: (kind: string) => void; canDecide: boolean; openId?: string; onOpen?: (id: string) => void;
}) {
  const { t, n, time, named } = useI18n();
  const short = useShort();
  const [chosen, setChosen] = useState<string[]>([]);
  const [approving, setApproving] = useState(false);
  if (rows.length === 0) return <p className="empty">{t('nothingWaiting')}</p>;
  const kinds = [...new Set(rows.map((r) => r.transactionType))];
  const several = canDecide ? shown.filter((r) => r.short) : [];
  const picked = several.filter((r) => chosen.includes(r.id));
  return (
    <>
      {kinds.length > 1 && <fieldset className="chips" aria-label={t('matter.kind')}>{['', ...kinds].map((k) => <button key={k} aria-pressed={k === kind} onClick={() => onKind(k)}>{k ? t(typeNames[k as RequestRow['transactionType']]) : t('all')} ({n(k ? rows.filter((r) => r.transactionType === k).length : rows.length)})</button>)}</fieldset>}
      {several.length > 1 && (
        <div className="chosen-bar">
          <label className="check"><input type="checkbox" checked={picked.length === several.length} ref={(box) => { if (box) box.indeterminate = picked.length > 0 && picked.length < several.length; }}
            onChange={(e) => setChosen(e.target.checked ? several.map((r) => r.id) : [])} />{t('many.all', { n: several.length })}</label>
          <button className="primary" disabled={picked.length === 0} onClick={() => setApproving(true)}>{picked.length ? t('many.approve', { n: picked.length }) : t('approve')}</button>
        </div>
      )}
      <ul className="requests inbox">
        {shown.map((r) => (
          <li key={r.id} className={[r.dueAt && new Date(r.dueAt) < new Date() ? 'late' : '', r.id === openId ? 'open' : ''].join(' ').trim() || undefined}>
            {several.length > 1 && <input type="checkbox" disabled={!r.short} title={r.short ? undefined : t('many.notThis')} aria-label={`${t('choose')}: ${named(r.subjectName)}`} checked={picked.includes(r)}
              onChange={(e) => setChosen(e.target.checked ? [...chosen, r.id] : chosen.filter((x) => x !== r.id))} />}
            <Initials name={r.requestedByName} />
            <div><Link to={`/approvals/${r.id}`} aria-current={r.id === openId || undefined} onClick={(e) => { if (onOpen && !e.ctrlKey && !e.metaKey && !e.shiftKey) { e.preventDefault(); onOpen(r.id); } }}>{t(typeNames[r.transactionType])}: {named(r.subjectName)}</Link>
              {short(r) && <span>{short(r)}</span>}<small><bdi>{r.requestedByName}</bdi> · <bdi>{time(r.requestedAt)}</bdi></small></div>
            {r.forName && <span>{t('inPlaceOf', { name: r.forName })}</span>}
            {r.waitingFor && <span>{t('waitsFor')}: {r.waitingFor.map((w) => w.name ?? (w.role && t(w.role))).join(', ')}</span>}
            {r.status && <Status value={r.status} />}
            {r.dueAt && <Due at={r.dueAt} />}
          </li>
        ))}
      </ul>
      {approving && <ApproveManyDialog rows={picked} onClose={() => { setApproving(false); setChosen([]); }} />}
    </>
  );
}

/** Each is approved by itself, as it was listed: whoever changed a request in the meantime gets a decision of its own. */
function ApproveManyDialog({ rows, onClose }: { rows: RequestRow[]; onClose: () => void }) {
  const { t, named } = useI18n();
  const message = useMessage();
  const errorText = useErrorText();
  const short = useShort();
  // As they were when the window opened. Those that are done leave the list behind it.
  const [list] = useState(rows);
  const send = useSend(async (comment: string) => {
    const failed: { row: RequestRow; why: string }[] = [];
    for (const row of list) {
      try { await api.post(`/approvals/${row.id}/approve`, { payloadHash: row.payloadHash, comment: comment || null }); } catch (error) { failed.push({ row, why: errorText(error) }); }
    }
    return failed;
  }, (failed) => { if (failed.length < list.length) message(t('many.done', { n: list.length - failed.length })); if (failed.length === 0) onClose(); });
  const failed = send.data;
  return (
    <FormDialog title={t('many.approve', { n: list.length })} submit={failed ? undefined : t('approve')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(String(form.get('comment')))}>
      {failed ? <><p className="wide">{t('many.failed', { n: failed.length })}</p><ul className="requests wide">{failed.map(({ row, why }) => <li key={row.id}><Link to={`/approvals/${row.id}`}>{t(typeNames[row.transactionType])}: {named(row.subjectName)}</Link><span className="error">{why}</span></li>)}</ul></> : <>
        <ul className="requests wide">{list.map((r) => <li key={r.id}><b>{t(typeNames[r.transactionType])}: {named(r.subjectName)}</b><span>{short(r)}</span></li>)}</ul>
        <div className="wide"><Field label={t('comment')}><input name="comment" maxLength={1000} /></Field></div>
      </>}
    </FormDialog>
  );
}

export function ApprovalPage() {
  const { id } = useParams();
  const request = useApi<RequestDetail>(`/approvals/${id}`);
  return <Loaded query={request}>{(r) => <Request key={r.payloadHash} request={r} />}</Loaded>;
}

function Request({ request: r, isInside = false }: { request: RequestDetail; isInside?: boolean }) {
  const { t, time, label, named } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const [comment, setComment] = useState('');
  const [correcting, setCorrecting] = useState(false);
  const [withdrawing, setWithdrawing] = useState(false);
  const [reassigning, setReassigning] = useState<RequestStep>();
  const who = (name: string | null) => name && label(name, name);
  const send = useSend(
    (decision: string) => api.post(`/approvals/${r.id}/${decision}`, { payloadHash: r.payloadHash, comment: comment || null }),
    () => {
      message(t('decided'));
      if (!isInside) navigate('/approvals');
    });
  const correctAt = {
    'employee.transfer': `/change?request=${r.id}`, 'employee.promotion': `/change?request=${r.id}`, 'employee.managerchange': `/change?request=${r.id}`,
    'employee.confirmation': '', 'employee.probationextension': '', 'employee.separation': '', 'employee.profile': `/employees/${r.subjectId}?tab=personal&request=${r.id}`,
    'recruitment.requisition': `/recruitment/${r.subjectId}`,
    'recruitment.offer': r.transactionType === 'recruitment.offer' ? `/applications/${r.payload.applicationId}` : '',
    'leave.request': '', 'leave.encashment': '', 'attendance.correction': '', 'attendance.overtime': '', 'attendance.swap': '/attendance?tab=swaps', 'attendance.comp': '',
    'pay.salary': '', 'loan.request': '', 'payroll.run': `/payroll/${r.subjectId}`, 'payroll.reversal': `/payroll/${r.subjectId}`, 'payroll.settlement': `/payroll/settlements/${r.subjectId}`, 'payroll.extra': `/payroll/extras/${r.subjectId}`,
    'travel.request': `/expenses?tab=trips&edit=${r.subjectId}`, 'expense.claim': `/expenses?tab=claims&edit=${r.subjectId}`,
    'performance.goals': r.transactionType === 'performance.goals' ? `/performance/goals/${r.payload.cycleId}/${r.payload.employmentId}` : '',
    'performance.results': `/performance?tab=cycles&cycle=${r.subjectId}`, 'performance.improvement': `/performance?tab=improvement&edit=${r.subjectId}`,
    'training.content': `/training-admin/versions/${r.subjectId}`, 'training.exam': `/exams/versions/${r.subjectId}`,
    'asset.request': '', 'discipline.decision': `/compliance/cases/${r.subjectId}`,
  }[r.transactionType];
  const steps = r.steps.filter((s) => s.revision === r.revision);
  const earlier = r.steps.filter((s) => s.revision < r.revision && s.comment);
  return (
    <Page isInside={isInside} title={`${t(typeNames[r.transactionType])}: ${named(r.subjectName)}`} note={<>{t('requestedBy')}: <bdi>{r.requestedByName}</bdi> · <bdi>{time(r.requestedAt)}</bdi> <Status value={r.status} /></>}
      actions={<>
        {r.canWithdraw && r.isMine && <button className="danger" onClick={() => setWithdrawing(true)}>{t('withdrawRequest')}</button>}
        {r.isMine && r.status === 'Returned' && (correctAt ? <Link className="button primary" to={correctAt}>{t('editAndResend')}</Link>
        : <button className="primary" onClick={() => setCorrecting(true)}>{t('editAndResend')}</button>)}
      </>}>
      {correcting && 'status' in r.payload && <StatusDialog start={r.payload.status} name={r.subjectName} requestId={r.id} onClose={() => setCorrecting(false)} />}
      {correcting && r.transactionType === 'leave.request' && <LeaveDialog leaveId={r.subjectId} start={r.payload} onClose={() => setCorrecting(false)} />}
      {correcting && r.transactionType === 'leave.encashment' && <EncashDialog employmentId={r.subjectId} start={r.payload} requestId={r.id} onClose={() => setCorrecting(false)} />}
      {correcting && r.transactionType === 'attendance.correction' && <CorrectionDialog employmentId={r.subjectId} start={r.payload} requestId={r.id} onClose={() => setCorrecting(false)} />}
      {correcting && r.transactionType === 'attendance.overtime' && <OvertimeDialog employmentId={r.subjectId} start={r.payload} requestId={r.id} onClose={() => setCorrecting(false)} />}
      {correcting && r.transactionType === 'attendance.comp' && <CompDialog employmentId={r.subjectId} start={r.payload} requestId={r.id} onClose={() => setCorrecting(false)} />}
      {correcting && r.transactionType === 'loan.request' && <LoanDialog loanId={r.subjectId} start={r.payload} onClose={() => setCorrecting(false)} />}
      {correcting && r.transactionType === 'pay.salary' && (r.payload.changes.length > 1 ? <SalaryListDialog start={r.payload} requestId={r.id} onClose={() => setCorrecting(false)} />
        : <SalaryDialog person={{ id: r.payload.changes[0].employmentId, name: r.payload.changes[0].name }} old={r.payload.changes[0].oldGross ?? undefined} reason={r.payload.reason} requestId={r.id}
            start={{ ...r.payload.changes[0], extras: r.payload.changes[0].parts.filter((p) => p.isExtra) }} onClose={() => setCorrecting(false)} />)}
      {correcting && r.transactionType === 'asset.request' && <WishDialog wishId={r.subjectId} start={{ ...r.payload, kind: r.payload.category }} onClose={() => setCorrecting(false)} />}
      <div className="request-body">
      <Card title={t('request')}>
        <Subject request={r} />
      </Card>
      <Card title={t('stepsAndApprovers')}>
        <ol className="steps">
          {[...earlier, ...steps].map((s) => (
            <li key={s.id} className={steps.some((x) => x !== s && x.order === s.order && x.revision === s.revision) ? 'together' : undefined}>
              <b><bdi>{s.approverName ?? (s.approverRole && t(s.approverRole))}</bdi></b> <Status value={s.state} />
              {s.state === 'Active' && s.dueAt && <> <Due at={s.dueAt} /></>}
              {s.state === 'Active' && r.canReassign && <button className="link" onClick={() => setReassigning(s)}>{t('giveToAnother')}</button>}
              {s.decidedAt && <span><bdi>{s.decidedByName}</bdi>{s.decidedForName && ` (${t('inPlaceOf', { name: s.decidedForName })})`} · <bdi>{time(s.decidedAt)}</bdi></span>}
              {s.comment && <q>{s.comment}</q>}
            </li>
          ))}
        </ol>
        {r.events.length > 0 && (
          <ul className="requests events">
            {r.events.map((e, i) => (
              <li key={i}><span>{t(`event.${e.kind}`, { from: who(e.from) ?? '', to: who(e.to) ?? '', name: e.byName })} · <bdi>{time(e.at)}</bdi></span>{e.comment && <q>{e.comment}</q>}</li>
            ))}
          </ul>
        )}
      </Card>
      </div>
      {withdrawing && <WithdrawDialog id={r.id} onClose={() => setWithdrawing(false)} />}
      {reassigning && <ReassignDialog id={r.id} step={reassigning} onClose={() => setReassigning(undefined)} />}
      {r.isMine && r.status === 'Pending' && <p className="hint">{t('ownRequest')}</p>}
      {r.canDecide && (
        <div className="decision">
          {r.decideFor && <p className="notice">{t('decidingFor', { name: r.decideFor })}</p>}
          <Field label={t('comment')}><input value={comment} maxLength={1000} onChange={(e) => { setComment(e.target.value); send.reset(); }} /></Field>
          <ErrorNote error={send.error} />
          <div className="actions end">
            <button className="danger" disabled={send.isPending} onClick={() => send.mutate('reject')}>{t('reject')}</button>
            <button disabled={send.isPending} onClick={() => send.mutate('return')}>{t('sendBack')}</button>
            <button className="primary" disabled={send.isPending} onClick={() => send.mutate('approve')}>{t('approve')}</button>
          </div>
        </div>
      )}
    </Page>
  );
}

function WithdrawDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((comment: string) => api.post(`/approvals/${id}/withdraw`, { comment }), () => { message(t('withdrawn')); onClose(); });
  return (
    <FormDialog title={t('withdrawRequest')} submit={t('withdrawRequest')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(String(form.get('comment')))}>
      <p className="wide">{t('withdrawNote')}</p>
      <div className="wide"><Field label={t('comment')}><input name="comment" maxLength={1000} /></Field></div>
    </FormDialog>
  );
}

function ReassignDialog({ id, step, onClose }: { id: string; step: RequestStep; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const [person, setPerson] = useState<{ id: string; name: string } | null>(null);
  const send = useSend((comment: string) => api.post(`/approvals/${id}/reassign`, { taskId: step.id, employmentId: person!.id, comment }), () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={t('giveToAnother')} submit={t('save')} onClose={onClose} error={send.error} busy={send.isPending || !person} onSubmit={(form) => send.mutate(String(form.get('comment')))}>
      <PersonPicker label={t('newApprover')} value={person} onChange={setPerson} />
      <Field label={t('reason')}><input name="comment" required maxLength={1000} /></Field>
    </FormDialog>
  );
}

function Due({ at }: { at: string }) {
  const { t, date } = useI18n();
  const isLate = new Date(at) < new Date();
  return <span className={`status ${isLate ? 'bad' : ''}`}>{t(isLate ? 'lateSince' : 'dueBy', { date: date(new Date(at).toLocaleDateString('sv-SE')) })}</span>;
}

/** Who decides in whose place, and for how long. */
function StandIns({ me }: { me: Me }) {
  const { t, date } = useI18n();
  const [adding, setAdding] = useState(false);
  const message = useMessage();
  const list = useApi<Delegation[]>('/delegations');
  const stop = useSend((id: string) => api.post(`/delegations/${id}/stop`, {}), () => message(t('saved')));
  return (
    <Card title={t('standIns')} actions={<button onClick={() => setAdding(true)}>{t('addStandIn')}</button>}>
      <p className="hint">{t('standInNote')}</p>
      <ErrorNote error={stop.error} />
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('noStandIns')}</p> : (
        <ul className="requests">
          {all.map((d) => (
            <li key={d.id}>
              <b>{t('standsIn', { from: d.fromName, to: d.toName })}</b><span>{date(d.start)} – {date(d.end)}{d.note && ` · ${d.note}`}</span>
              <span className={`status ${d.isRunning ? 'good' : ''}`}>{t(d.isRunning ? 'runs' : d.canStop ? 'Waiting' : 'over')}</span>
              {d.canStop && <button className="link" disabled={stop.isPending} onClick={() => stop.mutate(d.id)}>{t('stop')}</button>}
            </li>
          ))}
        </ul>
      )}</Loaded>
      {adding && <StandInDialog me={me} onClose={() => setAdding(false)} />}
    </Card>
  );
}

function StandInDialog({ me, onClose }: { me: Me; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const [from, setFrom] = useState<{ id: string; name: string } | null>(null);
  const [to, setTo] = useState<{ id: string; name: string } | null>(null);
  const send = useSend((body: object) => api.post('/delegations', body), () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={t('addStandIn')} submit={t('save')} onClose={onClose} error={send.error} busy={send.isPending || !to}
      onSubmit={(form) => send.mutate({ ...Object.fromEntries(form), fromEmploymentId: from?.id ?? null, toEmploymentId: to!.id })}>
      {me.roles.includes('HrAdmin') && <PersonPicker label={t('whoIsAway')} value={from} onChange={setFrom} />}
      <PersonPicker label={t('standIn')} value={to} onChange={setTo} />
      <Field label={t('from')}><input name="start" type="date" required min={today()} defaultValue={today()} /></Field>
      <Field label={t('to')}><input name="end" type="date" required min={today()} /></Field>
      <div className="wide"><Field label={t('note')}><input name="note" maxLength={200} /></Field></div>
    </FormDialog>
  );
}

function Subject({ request: { transactionType, payload, subjectName, subjectId } }: { request: RequestDetail }) {
  const { t, n, date, time, month, money, label, clock, language } = useI18n();
  const showPerson = useShowPerson();
  const more = useMoreFacts();
  const [days, duration, pay] = [useDays(), useDuration(), useMoney()];
  const span = (from: string | null, to: string | null) => (from || to) && `${from ? clock(from) : '–'} – ${to ? clock(to) : '–'}`;
  switch (transactionType) {
    case 'leave.request':
      return (
        <>
          <Facts items={[
            [t('leaveType'), <b>{(language === 'bn' && payload.leaveTypeBn) || payload.leaveType}{!payload.isPaid && ` (${t('unpaid')})`}</b>],
            [t('from'), date(payload.from)], [t('to'), date(payload.to)], [t('days'), <b>{days(payload.days)}</b>],
            [t('balanceAfter'), payload.balanceAfter !== null && days(payload.balanceAfter)], [t('reason'), payload.reason],
            [t('document'), payload.documentId && t('documentWithHr')], ...(payload.isHalfDay && payload.more?.half ? [[t('leaveMore.half'), t(`leaveMore.half.${payload.more.half as 'First'}`)] as [string, string]] : []),
            ...(payload.standIn ? [[t('leaveMore.standIn'), payload.standIn] as [string, string]] : []), ...more('leaveMore', payload.more),
          ]} />
          {payload.alsoAway > 0 && <p className="notice">{t('alsoAway', { n: payload.alsoAway })}{payload.isMany && <b> {t('manyAway', { n: payload.alsoAway + 1, all: payload.teamSize! })}</b>}</p>}
        </>
      );
    case 'leave.encashment':
      return (
        <Facts items={[
          [t('leaveType'), (language === 'bn' && payload.leaveTypeBn) || payload.leaveType], [t('year'), String(payload.year)], [t('days'), <b>{days(payload.days)}</b>],
          [t('balanceAfter'), days(payload.balanceAfter)], [t('note'), payload.note],
        ]} />
      );
    case 'attendance.correction':
      return (
        <Facts items={[
          [t('date'), date(payload.date)], [t('clockShows'), span(payload.oldIn, payload.oldOut)], [t('correctTimes'), <b>{span(payload.in, payload.out)}</b>], [t('reason'), payload.reason],
        ]} />
      );
    case 'attendance.comp':
      return (
        <Facts items={[
          [t('date'), date(payload.date)], [t('freeday.free'), payload.holiday ?? t('weeklyOff')], [t('clockShows'), span(payload.in, payload.out)], [t('worked'), duration(payload.worked)],
          [t('freeday.earned'), <b>{days(payload.days)}</b>], [t('reason'), payload.reason],
        ]} />
      );
    case 'attendance.swap':
      return (
        <>
          <Facts items={[[t('swap.with'), <b>{payload.partner}</b>], [t('note'), payload.note]]} />
          <div className="scroll"><table>
            <thead><tr><th>{t('date')}</th><th>{subjectName}</th><th>{payload.partner}</th></tr></thead>
            <tbody>{payload.days.map((d) => <tr key={d.date}><td>{date(d.date)}</td><td>{d.askerShift ?? t('dayOff')} → <b>{d.partnerShift ?? t('dayOff')}</b></td><td>{d.partnerShift ?? t('dayOff')} → <b>{d.askerShift ?? t('dayOff')}</b></td></tr>)}</tbody>
          </table></div>
          {payload.warnings.length > 0 && <><p className="notice">{t('roster.look')}</p><Warnings list={payload.warnings} /></>}
        </>
      );
    case 'attendance.overtime':
      return (
        <Facts items={[
          [t('date'), date(payload.date)], [t('clockShows'), span(payload.in, payload.out)], [t('overtimeOnClock'), duration(payload.worked)], [t('overtime'), <b>{duration(payload.minutes)}</b>],
          [t('reason'), payload.reason],
        ]} />
      );
    case 'pay.salary':
      return <><Facts items={[[t('reason'), payload.reason]]} />{payload.changes.length === 1 ? <SalaryOutcome change={payload.changes[0]} /> : <SalaryTable changes={payload.changes} />}</>;
    case 'payroll.run':
      return (
        <>
          <RunSums {...payload} />
          {Object.keys(payload.issues).length + payload.leftOut > 0 && (
            <p className="notice">{t('toCheck')}: {[...Object.entries(payload.issues).map(([code, count]) => `${label(`issue.${code}`, code)} (${n(count)})`), payload.leftOut > 0 && t('leftOut', { n: payload.leftOut })].filter(Boolean).join(' · ')}</p>
          )}
          <Components list={payload.components} />
        </>
      );
    case 'payroll.reversal':
      return (
        <>
          <Facts items={[[t('month'), month(payload.month)], [t('net'), <b>{money(payload.net, payload.currency)}</b>], [t('peopleCount'), n(payload.people)], [t('reason'), payload.reason]]} />
          <p className="notice">{t('run.reverseNote', { month: month(payload.month) })}</p>
        </>
      );
    case 'payroll.extra':
      return (
        <>
          <Facts items={[[t('extra.month'), month(payload.month)], [t('component'), (language === 'bn' && payload.componentBn) || payload.component], [t('peopleCount'), n(payload.people)], [t('amount'), <b>{money(payload.total, payload.currency)}</b>]]} />
          <div className="scroll"><table>
            <thead><tr><th>{t('department')}</th><th className="num">{t('peopleCount')}</th><th className="num">{t('amount')}</th></tr></thead>
            <tbody>{payload.parts.map((p) => <tr key={p.department}><td>{p.department}</td><td className="num">{n(p.people)}</td><td className="num">{money(p.amount, payload.currency)}</td></tr>)}</tbody>
          </table></div>
          <p><Link to={`/payroll/extras/${subjectId}`}>{t('extra.seeList')}</Link></p>
        </>
      );
    case 'payroll.settlement':
      return <div className="payslip"><SettlementFacts sheet={payload.sheet} reason={null} /><SettlementLines sheet={payload.sheet} net={payload.net} />{payload.note && <p>{t('note')}: {payload.note}</p>}</div>;
    case 'loan.request':
      return (
        <Facts items={[
          [t('loanKind'), (language === 'bn' && payload.productBn) || payload.product], [t('amount'), <b>{pay(payload.amount)}</b>], [t('interest'), payload.interest > 0 && pay(payload.interest)],
          [t('installments'), n(payload.installments)], [t('installment'), <b>{pay(payload.installment)}</b>], [t('firstMonth'), month(payload.firstMonth)],
          [t('otherLoansNow'), payload.otherLoans > 0 && pay(payload.otherLoans)], [t('whatFor'), payload.reason], ...(payload.guarantor ? [[t('loanGuarantor'), payload.guarantor] as [string, string]] : []),
        ]} />
      );
    case 'asset.request':
      return (
        <Facts items={[
          [t('asset.kind'), <b>{(language === 'bn' && payload.categoryBn) || payload.category}</b>], [t('reason'), payload.reason], [t('neededBy'), payload.neededBy && date(payload.neededBy)],
          [t('asset.state.InStock'), n(payload.inStock)], [t('asset.hasNow'), payload.hasNow.join(', ')],
        ]} />
      );
    case 'discipline.decision':
      return (
        <>
          <Facts items={[
            [t('number'), payload.number], [t('comp.outcome'), <b>{t(`comp.outcome.${payload.outcome}`)}</b>], [t('comp.warningsNow'), n(payload.earlierWarnings)], [t('comp.noticeTitle'), payload.noticedOn && date(payload.noticedOn)],
            [t('comp.hearingTitle'), payload.hearingAt && time(payload.hearingAt)],
          ]} />
          {([['comp.noticeTitle', payload.notice], ['comp.answerTitle', payload.answer ?? t('comp.noAnswerCame')], ['comp.hearingNotes', payload.hearingNotes], ['reason', payload.reason]] as const).map(([key, text]) => text && <div key={key}><h3 className="gap-above">{t(key)}</h3><p className="long">{text}</p></div>)}
        </>
      );
    case 'performance.goals':
      return <><Facts items={[[t('cycle'), payload.cycle]]} />{payload.isChange && <p className="notice">{t('goalsChangeNote')}</p>}<GoalLines goals={payload.goals} isChange={payload.isChange} /></>;
    case 'performance.results':
      return <><p className="hint">{t('resultsApproveNote')}</p><Results results={payload} /></>;
    case 'performance.improvement':
      return <><Facts items={[[t('from'), date(payload.from)], [t('to'), date(payload.to)]]} /><h3>{t('reason')}</h3><p className="long">{payload.reason}</p>{payload.support && <><h3>{t('ourHelp')}</h3><p className="long">{payload.support}</p></>}<PlanSteps steps={payload.steps} /></>;
    case 'training.content':
      return (
        <>
          <Facts items={[[t('lms.course'), <b>{payload.course}</b>], [t('lms.versionTitle'), n(payload.version)], [t('lms.effectiveFrom'), date(payload.effectiveFrom)], [t('lms.mustRepeat'), t(payload.mustRepeat ? 'yes' : 'no')], [t('lms.whatIsNew'), payload.note]]} />
          <h3>{t('lms.content')}</h3><ul className="criteria">{payload.items.map((x, i) => <li key={i}>{x}</li>)}</ul>
          <p className="actions end"><Link className="button" to={`/training-admin/versions/${payload.versionId}`}>{t('lms.readContent')}</Link></p>
        </>
      );
    case 'training.exam':
      return (
        <>
          <Facts items={[
            [t('lms.exam'), <b>{payload.exam}</b>], [t('lms.course'), payload.course ?? t('lms.standsAlone')], [t('lms.versionTitle'), n(payload.version)], [t('lms.questions'), n(payload.questions)], [t('lms.marks'), n(payload.marks)], [t('lms.toPass'), t('percent', { n: payload.passPercent })],
            [t('lms.rules.minutes'), n(payload.minutes)], [t('lms.rules.attempts'), n(payload.attempts)], [t('lms.rules.wrongPercent'), n(payload.wrongPercent)],
          ]} />
          <p className="actions end"><Link className="button" to={`/exams/versions/${payload.versionId}`}>{t('lms.readQuestions')}</Link></p>
        </>
      );
    case 'travel.request':
      return (
        <>
          <Facts items={[
            [t('purpose'), <b>{payload.purpose}</b>], [t('destination'), payload.destination], [t('from'), date(payload.from)], [t('to'), date(payload.to)], [t('days'), days(payload.days)],
            [t('dailyAllowance'), payload.perDay > 0 && pay(payload.perDay)], [t('otherCosts'), pay(payload.estimate)], [t('expectedTotal'), <b>{pay(payload.estimate + payload.perDay * payload.days)}</b>],
            [t('advanceWanted'), payload.advance > 0 && pay(payload.advance)], ...more('tripMore', payload.more),
          ]} />
          {payload.legs.length > 0 && <><h3>{t('journey')}</h3><ul className="requests">{payload.legs.map((l, i) => <li key={i}><b>{l.from} – {l.to}</b><span>{date(l.date)} · {l.by}</span></li>)}</ul></>}
        </>
      );
    case 'expense.claim':
      return <><Facts items={[[t('whatFor'), <b>{payload.title}</b>]]} />{payload.findings.length > 0 && <p className="notice">{t('findingsNote', { n: payload.findings.length })}</p>}<ClaimSums claim={payload} /></>;
    case 'recruitment.requisition':
      return (
        <>
          <Facts items={[
            [t('position'), payload.position], [t('department'), payload.department], [t('grade'), payload.grade],
            [t('seatsWanted'), n(payload.seats)], [t('vacant'), n(payload.vacant)], [t('hiringManager'), payload.hiringManager],
            [t('neededBy'), date(payload.neededBy)], [t('whyNeeded'), payload.reason], ...more('reqMore', payload.more),
          ]} />
          <h3>{t('jobDescription')}</h3><p className="long">{payload.description}</p>
          <h3>{t('criteria')}</h3><Criteria list={payload.criteria} />
        </>
      );
    case 'recruitment.offer':
      return (
        <Facts items={[
          [t('salary'), <b>{money(payload.salary, payload.currency)}</b>], [t('position'), payload.position], [t('department'), payload.department],
          [t('grade'), payload.grade], [t('startDate'), date(payload.startDate)], [t('manager'), payload.manager], [t('requisition'), payload.number], ...more('offerMore', payload.more),
        ]} />
      );
    case 'employee.confirmation':
    case 'employee.probationextension':
    case 'employee.separation': {
      const { status, job, reports } = payload;
      return (
        <>
          <Facts items={[
            [t(status.event === 'Separation' ? 'lastDay' : status.event === 'Confirmation' ? 'confirmedOn' : 'newProbationEnd'), <b>{date(status.until ?? status.date)}</b>],
            [t('reason'), label(`reason.${status.reasonCode}`, status.reasonCode)], ...(status.noticeOn ? [[t('noticeOn'), date(status.noticeOn)] as [string, string]] : []), [t('position'), job.position], [t('department'), job.department],
            [t('manager'), job.manager], [t('hireDate'), date(payload.hireDate)], [t('probationUntil'), payload.probationUntil && date(payload.probationUntil)],
          ]} />
          {status.note && <><h3>{t('note')}</h3><p className="long">{status.note}</p></>}
          {reports.length > 0 && <p className="notice">{job.manager ? t('reportsMove', { names: reports.join(', '), manager: job.manager }) : t('reportsAlone', { names: reports.join(', ') })}</p>}
        </>
      );
    }
    case 'employee.profile': {
      return (
        <div className="scroll">
          <table className="compare">
            <thead><tr><td /><th>{t('current')}</th><th>{t('proposed')}</th></tr></thead>
            <tbody>{payload.changes.map((c) => <tr key={c.field} className="changed"><th>{t(c.field)}</th><td>{showPerson(c.field, c.before) || '–'}</td><td>{showPerson(c.field, c.after) || '–'}</td></tr>)}</tbody>
          </table>
        </div>
      );
    }
    default:
      return (
        <>
          <Facts items={[
            [t('effectiveDate'), date(payload.change.effectiveFrom)], [t('reason'), label(`reason.${payload.change.reasonCode}`, payload.change.reasonCode)],
          ]} />
          {payload.change.note && <><h3>{t('note')}</h3><p className="long">{payload.change.note}</p></>}
          <Compare before={payload.before} after={payload.after} />
        </>
      );
  }
}

export function Criteria({ list }: { list: Criterion[] }) {
  const { t } = useI18n();
  return <ul className="criteria">{list.map((c) => <li key={c.text}>{c.text} {c.required && <span className="status wait">{t('required')}</span>}</li>)}</ul>;
}

export function Compare({ before, after }: { before: Job; after: Job }) {
  const { t } = useI18n();
  return (
    <div className="scroll">
      <table className="compare">
        <thead><tr><td /><th>{t('current')}</th><th>{t('proposed')}</th></tr></thead>
        <tbody>
          {(['position', 'department', 'grade', 'manager'] as const).map((key) => (
            <tr key={key} className={before[key] !== after[key] ? 'changed' : undefined}>
              <th>{t(key)}</th><td>{before[key] ?? t('none')}</td><td>{after[key] ?? t('none')}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
