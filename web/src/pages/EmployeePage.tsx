import { Fragment, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { api, download, isHrIn, isPartHrIn, rolesIn, useApi, type AreaKey, type Contract, type DocumentKind, type Employee, type EmployeeDocument, type EmployeeStatus, type EmploymentType, type Me, type OpenPoint, type PaperReading, type Personal, type Reason, type RequestDetail, type StatusChange, type StatusEvent } from '../api';
import { Face } from '../Shell';
import { ExitTab } from './Exits';
import { PhotoDialog } from './Photo';
import { useI18n } from '../i18n';
import { EmployeeAssets } from './Assets';
import { EmployeeAttendance } from './Attendance';
import { OwnFields } from './CustomFields';
import { EmployeeLeave } from './Leave';
import { Card, Facts, Field, FormDialog, Loaded, Page, Tabs, newId, today, useMessage, useSend } from '../ui';
import { employmentTypes, HireDialog } from './Employees';
import { listsOf, PersonInputs, PersonView, readPerson } from './PersonFields';
import { Profile } from './Skills';
import { PersonCases, PersonOverview, PersonPerformanceTab } from './PersonOverview';
import { readTerms, TermsDialog, TermsInputs, WorkDialog } from './WorkFields';
import { EmployeePay } from './Salary';
import { EmployeeTasks } from './Tasks';
import { EmployeeTrainings } from './Training';

const tones: Record<EmployeeStatus, string> = { NotStarted: '', Probation: 'wait', Employed: 'good', Leaving: 'wait', Left: 'bad' };
const documentKinds: DocumentKind[] = ['Contract', 'Identity', 'Certificate', 'Medical', 'Letter', 'Other'];
export function EmployeePage({ me }: { me: Me }) {
  const { id } = useParams();
  const { t, date } = useI18n();
  const [params, setParams] = useSearchParams();
  const [asking, setAsking] = useState<StatusEvent>();
  const [rehiring, setRehiring] = useState(false);
  const [picturing, setPicturing] = useState(false);
  const query = useApi<Employee>(`/employees/${id}`);
  const isSelf = me.employmentId === id;
  return (
    <>
      <Link to="/employees">{t('backToList')}</Link>
      <Loaded query={query}>{(e) => {
        const job = e.assignment ?? e.history[0];
        const { isHrHere: isHr, mayEnter: canEdit } = e;
        const hrFor = (area: AreaKey) => isHrIn(me, area) || isPartHrIn(me, area);
        const isNear = isSelf || job.managerId === me.employmentId;
        const on = (area: AreaKey) => !me.off.includes(area);
        const all: [boolean, 'overview' | 'performance' | 'cases' | 'job' | 'personal' | 'documents' | 'history' | 'tasks' | 'attendance' | 'leave' | 'skills' | 'training' | 'pay' | 'assets' | 'exit', string][] = [
          [true, 'overview', t('p360.title')], [true, 'job', t('jobInfo')],
          [on('attendance') && (isNear || hrFor('attendance')), 'attendance', t('attendance')],
          [on('leave') && (isNear || hrFor('leave')), 'leave', t('leave')],
          [on('performance') && (isNear || isHrIn(me, 'performance')), 'performance', t('performance')],
          [on('performance') && (isNear || isHrIn(me, 'performance')), 'skills', t('skills')],
          [on('training') && (isNear || isHrIn(me, 'training')), 'training', t('training')],
          [e.canSeePrivate, 'personal', t('personal')], [e.canSeePrivate, 'documents', t('documents')],
          [on('payroll') && rolesIn(me, 'payroll').some((r) => r === 'Payroll' || r === 'HrHead'), 'pay', t('salary')],
          [on('assets') && (isNear || isHrIn(me, 'assets') || rolesIn(me, 'assets').includes('AssetManager')), 'assets', t('asset.things')],
          // Not on the own page: a case is opened to the person from the notice on, under compliance.
          [on('compliance') && !isSelf && rolesIn(me, 'compliance').some((r) => r === 'HrHead' || r === 'CaseHandler'), 'cases', t('comp.tab.cases')],
          [e.lastDay !== null && e.canSeePrivate, 'exit', t('exit.title')],
          [true, 'tasks', t('tasks')], [true, 'history', t('history')],
        ];
        const names = all.filter(([shows]) => shows).map(([, key, text]): [typeof key, string] => [key, text]);
        const tab = names.find(([key]) => key === params.get('tab'))?.[0] ?? 'overview';
        const stays = e.lastDay === null;
        const canAsk = stays && !isSelf && (isHr || me.isManager);
        const years = Math.floor((Date.parse(today()) - Date.parse(e.hireDate)) / (365.25 * 86_400_000));
        return (
          <Page title={e.fullName} mark={e.canSeePrivate && (canEdit || isSelf) ? <button className="plain face" title={t('photo.change')} aria-label={t('photo.change')} onClick={() => setPicturing(true)}><Face id={e.id} name={e.fullName} photoId={e.photoId} large /></button> : <Face id={e.id} name={e.fullName} photoId={e.photoId} large />}
            note={<>{e.employeeNo} <span className={`status ${tones[e.status]}`}>{t(`status.${e.status}`)}</span></>}
            actions={<>
              {canAsk && e.status !== 'NotStarted' && e.probationUntil && !e.confirmedOn && (
                <><button onClick={() => setAsking('ProbationExtension')}>{t('ProbationExtension')}</button><button onClick={() => setAsking('Confirmation')}>{t('Confirmation')}</button></>
              )}
              {canAsk && <button className="danger" onClick={() => setAsking('Separation')}>{t('Separation')}</button>}
              {isSelf && stays && <button className="danger" onClick={() => setAsking('Separation')}>{t('resign')}</button>}
              {e.status === 'Left' && canEdit && <button onClick={() => setRehiring(true)}>{t('Rehire')}</button>}
              {canAsk && <Link className="button primary" to={`/change?employee=${e.id}`}>{t('change')}</Link>}
            </>}>
            {tab !== 'job' && <div className="card key-facts"><Facts items={[
              [t('position'), job.position], [t('department'), job.department], [t('grade'), job.grade],
              [t('manager'), job.managerId && job.manager ? <Link to={`/employees/${job.managerId}`}>{job.manager}</Link> : null],
              [t('hireDate'), <>{date(e.hireDate)}{years > 0 && e.status !== 'Left' && <small> · {t('serviceFor', { n: years })}</small>}</>], ...(e.lastDay ? [[t('matter.LastDay'), date(e.lastDay)] as [string, string]] : []),
            ]} /></div>}
            <Tabs names={names} current={tab} onChange={(next) => setParams(next === 'overview' ? {} : { tab: next }, { replace: true })} />
            {tab === 'overview' && <PersonOverview employee={e} tabs={names.map(([key]) => key)} />}
            {tab === 'job' && <JobTab employee={e} canEdit={canEdit} />}
            {tab === 'personal' && <><PersonalTab id={e.id} me={me} canEdit={canEdit} /><OwnFields id={e.id} canEdit={canEdit && rolesIn(me, 'employees').includes('HrAdmin')} /></>}
            {tab === 'documents' && <DocumentsTab id={e.id} me={me} isHr={canEdit} />}
            {tab === 'attendance' && <EmployeeAttendance id={e.id} canAsk={hrFor('attendance')} />}
            {tab === 'leave' && <EmployeeLeave id={e.id} canApply={hrFor('leave')} />}
            {tab === 'performance' && <PersonPerformanceTab id={e.id} />}
            {tab === 'cases' && <PersonCases id={e.id} />}
            {tab === 'skills' && <Profile id={e.id} />}
            {tab === 'training' && <EmployeeTrainings id={e.id} />}
            {tab === 'assets' && <><EmployeeAssets id={e.id} />{(isHr || isSelf) && <Clearance id={e.id} isHr={isHr} />}</>}
            {tab === 'exit' && <ExitTab id={e.id} />}
            {tab === 'pay' && <EmployeePay id={e.id} />}
            {tab === 'tasks' && <EmployeeTasks id={e.id} canAdd={isHr || job.managerId === me.employmentId} />}
            {tab === 'history' && <HistoryTab employee={e} />}
            {asking && <StatusDialog onClose={() => setAsking(undefined)} name={e.fullName} isSelf={isSelf}
              start={{ employmentId: e.id, event: asking, date: today(), until: null, reasonCode: isSelf ? 'RESIGNED' : '', note: null }} />}
            {picturing && <PhotoDialog id={e.id} has={e.photoId !== null} onClose={() => setPicturing(false)} />}
            {rehiring && <HireDialog rehire={{ id: e.id, name: e.fullName }} onClose={() => setRehiring(false)} />}
          </Page>
        );
      }}</Loaded>
    </>
  );
}

function JobTab({ employee: e, canEdit }: { employee: Employee; canEdit: boolean }) {
  const { t, date } = useI18n();
  const [renewing, setRenewing] = useState(false);
  const [working, setWorking] = useState(false);
  const [terms, setTerms] = useState<Contract>();
  const [chosen, setAsOf] = useState<string>();
  // Somebody who has not started yet is shown as on the first day, and somebody who has left as on the last.
  const asOf = chosen ?? [e.lastDay && e.lastDay < today() ? e.lastDay : today(), e.hireDate].sort()[1];
  const on = useApi<Employee>(`/employees/${e.id}?asOf=${asOf}`, asOf !== '');
  return (
    <>
      <Card title={t('jobInfo')} actions={
        <Field label={t('asOf')}><input type="date" required value={asOf} onChange={(event) => setAsOf(event.target.value)} /></Field>
      }>
        <Loaded query={on}>{({ assignment: a }) => (a ? (
          <Facts items={[
            [t('position'), a.position], [t('department'), a.department], [t('grade'), a.grade],
            [t('manager'), a.manager], [t('hireDate'), date(e.hireDate)], [t('probationUntil'), e.probationUntil && date(e.probationUntil)],
            [t('confirmedOn'), e.confirmedOn && date(e.confirmedOn)], ...(e.lastDay ? [[t('lastDay'), date(e.lastDay)] as [string, string]] : []),
            [t('email'), e.email && <bdi>{e.email}</bdi>], [t('phone'), e.phone && <bdi>{e.phone}</bdi>],
          ]} />
        ) : <p className="empty">{t('notEmployed')}</p>)}</Loaded>
      </Card>
      <Card title={t('wd.title')} actions={canEdit && <button onClick={() => setWorking(true)}>{t('edit')}</button>}>
        <Facts items={[
          ...(['workEmail', 'workPhone', 'extension', 'building', 'floor', 'desk'] as const).map((k): [string, string | null] => [t(`wd.${k}`), e.work[k]]),
          [t('wd.seniorityFrom'), e.work.seniorityFrom && date(e.work.seniorityFrom)], [t('wd.otherManager'), e.otherManager], [t('wd.hrPartner'), e.hrPartner], [t('wd.retiresOn'), e.retiresOn && date(e.retiresOn)],
          ...(e.mayReturn !== null ? [[t('wd.mayReturn'), [t(e.mayReturn ? 'yes' : 'no'), e.mayReturnNote].filter(Boolean).join(' · ')] as [string, string]] : []),
        ]} />
      </Card>
      <Card title={t('contracts')} actions={canEdit && e.lastDay === null && <button onClick={() => setRenewing(true)}>{t('addContract')}</button>}>
        <ul className="requests">
          {e.contracts.map((c) => (
            <li key={c.from}><b>{t(c.type)}</b><span>{date(c.from)} – {c.until ? date(c.until) : t('noEnd')}</span>{c.note && <span>{c.note}</span>}
              {c.terms && <span>{[c.terms.number, c.terms.category && t(`ct.category.${c.terms.category}`), c.terms.workPlace && t(`ct.workPlace.${c.terms.workPlace}`), c.terms.weeklyHours && t('ct.hours', { n: c.terms.weeklyHours }),
                c.terms.fullTimePercent && c.terms.fullTimePercent < 100 && t('percent', { n: c.terms.fullTimePercent }), c.terms.employeeNoticeDays !== null && t('ct.noticeShort', { n: c.terms.employeeNoticeDays })].filter(Boolean).join(' · ')}</span>}
              {canEdit && <button className="link" onClick={() => setTerms(c)}>{t('ct.title')}</button>}</li>
          ))}
        </ul>
      </Card>
      {working && <WorkDialog employee={e} onClose={() => setWorking(false)} />}
      {terms && <TermsDialog id={e.id} contract={terms} onClose={() => setTerms(undefined)} />}
      {renewing && <ContractDialog id={e.id} onClose={() => setRenewing(false)} />}
    </>
  );
}

function ContractDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const [type, setType] = useState<EmploymentType>('Permanent');
  const send = useSend((body: object) => api.post(`/employees/${id}/contracts`, body), () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={t('addContract')} submit={t('save')} onClose={onClose} error={send.error} busy={send.isPending}
      onSubmit={(form) => send.mutate({ type, from: form.get('from'), until: form.get('until') || null, note: form.get('note'), terms: readTerms(form) })}>
      <Field label={t('employmentType')}>
        <select value={type} onChange={(e) => setType(e.target.value as EmploymentType)}>{employmentTypes.map((x) => <option key={x} value={x}>{t(x)}</option>)}</select>
      </Field>
      <Field label={t('from')}><input name="from" type="date" required defaultValue={today()} /></Field>
      <Field label={t('contractUntil')}><input name="until" type="date" required={type === 'FixedTerm'} /></Field>
      <Field label={t('note')}><input name="note" maxLength={200} /></Field>
      <TermsInputs />
    </FormDialog>
  );
}

/** For a confirmation, a longer probation or a separation. With a request id it corrects a returned one. */
export function StatusDialog({ start, name, isSelf = false, requestId, onClose }: { start: StatusChange; name: string; isSelf?: boolean; requestId?: string; onClose: () => void }) {
  const { t, label } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const [key] = useState(() => newId());
  const reasons = useApi<Reason[]>('/event-reasons');
  const send = useSend((body: StatusChange) => requestId
    ? api.post<{ requestId: string }>(`/employee-changes/status/${requestId}/resubmit`, body)
    : api.post<{ requestId: string }>('/employee-changes/status', body, { 'Idempotency-Key': key }),
  (result) => { message(t('sent')); onClose(); navigate(`/approvals/${result.requestId}`); });
  const list = reasons.data?.filter((r) => r.event === start.event) ?? [];
  return (
    <FormDialog title={`${isSelf ? t('resign') : t(start.event)}: ${name}`} submit={t('submit')} onClose={onClose} error={send.error ?? reasons.error} busy={send.isPending || !reasons.data}
      onSubmit={(form) => send.mutate({
        ...start, date: String(form.get('date') ?? start.date), until: (form.get('until') as string) || null, reasonCode: String(form.get('reasonCode') ?? start.reasonCode), note: (form.get('note') as string) || null, noticeOn: (form.get('noticeOn') as string) || null,
      })}>
      {start.event !== 'ProbationExtension' && (
        <Field label={t(start.event === 'Separation' ? 'lastDay' : 'confirmedOn')}><input name="date" type="date" required defaultValue={start.date} /></Field>
      )}
      {start.event === 'Separation' && <Field label={t('noticeOn')}><input name="noticeOn" type="date" defaultValue={start.noticeOn ?? (isSelf ? today() : '')} /></Field>}
      {start.event === 'ProbationExtension' && <Field label={t('newProbationEnd')}><input name="until" type="date" required defaultValue={start.until ?? ''} /></Field>}
      {!isSelf && reasons.data && (
        <Field label={t('reason')}>
          <select name="reasonCode" required defaultValue={start.reasonCode || (list.length === 1 ? list[0].code : '')}>
            <option value="">{t('choose')}</option>{list.map((r) => <option key={r.code} value={r.code}>{label(`reason.${r.code}`, r.name)}</option>)}
          </select>
        </Field>
      )}
      <div className="wide"><Field label={t('note')}><textarea name="note" maxLength={1000} defaultValue={start.note ?? ''} /></Field></div>
      {start.event === 'Separation' && !isSelf && <p className="hint wide">{t('separationNote')}</p>}
      <p className="hint wide">{t('afterAll')}</p>
    </FormDialog>
  );
}

function PersonalTab({ id, me, canEdit }: { id: string; me: Me; canEdit: boolean }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  // A profile change that HR sent back opens here, with what was asked for already filled in.
  const requestId = params.get('request');
  const request = useApi<RequestDetail>(`/approvals/${requestId}`, !!requestId);
  const [editing, setEditing] = useState(!!requestId);
  const query = useApi<Personal>(`/employees/${id}/personal`);
  const close = () => { setEditing(false); setParams({ tab: 'personal' }, { replace: true }); };
  return (
    <Loaded query={query}>{(p) => {
      const asked = requestId && request.data?.transactionType === 'employee.profile' ? Object.fromEntries(request.data.payload.changes.map((c) => [c.field, c.after])) : {};
      return (
        <>
          <Card title={t('personal')} actions={(canEdit || me.employmentId === id) && <button onClick={() => setEditing(true)}>{t(canEdit ? 'edit' : 'askChange')}</button>}>
            <PersonView person={p} />
          </Card>
          {editing && (!requestId || request.data) && <PersonalDialog id={id} start={{ ...p, ...asked }} direct={canEdit && !requestId} requestId={requestId} onClose={close} />}
        </>
      );
    }}</Loaded>
  );
}

function PersonalDialog({ id, start, direct, requestId, onClose }: { id: string; start: Personal; direct: boolean; requestId: string | null; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const [lists, setLists] = useState(listsOf(start));
  const send = useSend(async (body: object) => direct ? { ...(await api.put<object>(`/employees/${id}/personal`, body)), requestId: '' }
    : api.post<{ requestId: string }>(`/employee-changes/profile${requestId ? `/${requestId}/resubmit` : ''}`, body),
  (result) => {
    message(t(direct ? 'saved' : 'sent'));
    onClose();
    if (!direct) navigate(`/approvals/${result.requestId}`);
  });
  return (
    <FormDialog title={t('personal')} submit={t(direct ? 'save' : 'submit')} onSubmit={(form) => send.mutate(readPerson(form, lists))} onClose={onClose} error={send.error} busy={send.isPending} isWide>
      <PersonInputs start={start} lists={lists} onLists={setLists} />
      {!direct && <p className="hint wide">{t('profileNote')}</p>}
    </FormDialog>
  );
}

function DocumentsTab({ id, me, isHr }: { id: string; me: Me; isHr: boolean }) {
  const { t, date, label } = useI18n();
  const message = useMessage();
  const [adding, setAdding] = useState(false);
  const [removing, setRemoving] = useState<EmployeeDocument>();
  const documents = useApi<EmployeeDocument[]>(`/employees/${id}/documents`);
  const assistant = useApi<{ isSetUp: boolean }>('/assistant');
  const [draft, setDraft] = useState<PaperReading>();
  const [file, setFile] = useState<File>();
  const read = useSend(() => { const form = new FormData(); form.append('file', file!); return api.post<PaperReading>(`/employees/${id}/documents/read`, form); }, setDraft);
  const open = () => { setDraft(undefined); setFile(undefined); read.reset(); setAdding(true); };
  const add = useSend((form: FormData) => api.post(`/employees/${id}/documents`, form), () => { message(t('saved')); setAdding(false); });
  const remove = useSend((d: EmployeeDocument) => api.remove(`/employees/${id}/documents/${d.id}`), () => { message(t('removed')); setRemoving(undefined); });
  return (
    <Card title={t('documents')} actions={(isHr || me.employmentId === id) && <button onClick={open}>{t('addDocument')}</button>}>
      <Loaded query={documents}>{(list) => list.length === 0 ? <p className="empty">{t('noDocuments')}</p> : (
        <ul className="requests">
          {list.map((d) => (
            <li key={d.id}>
              <button className="link" onClick={() => download(`/employees/${id}/documents/${d.id}/file`, d.fileName)}>{d.title}</button>
              <span>{t(`document.${d.kind}`)} · <bdi>{d.fileName}</bdi> · {d.addedByName}</span>
              {d.expiresOn && <span className={`status ${d.expiresOn < today() ? 'bad' : ''}`}>{t('until', { date: date(d.expiresOn) })}</span>}
              {isHr && !d.isShared && <span className="status">{t('Hr')}</span>}
              {isHr && <button className="link" onClick={() => setRemoving(d)}>{t('remove')}</button>}
            </li>
          ))}
        </ul>
      )}</Loaded>
      {adding && (
        <FormDialog title={t('addDocument')} submit={t('save')} onClose={() => setAdding(false)} error={add.error ?? read.error} busy={add.isPending}
          onSubmit={(form) => { if (!form.get('expiresOn')) form.delete('expiresOn'); add.mutate(form); }}>
          <div className="wide"><Field label={t('documentFile')}><input name="file" type="file" required accept=".pdf,.docx,.jpg,.jpeg,.png" onChange={(e) => { setFile(e.target.files?.[0]); setDraft(undefined); }} /></Field></div>
          {assistant.data?.isSetUp && file && <p className="wide"><button type="button" disabled={read.isPending} onClick={() => read.mutate(undefined)}>{t(read.isPending ? 'thinking' : 'doc.read')}</button> {draft && <small role="status">{draft.problem ? label(`error.${draft.problem}`, draft.problem) : t('doc.checkReading')}</small>}</p>}
          <Fragment key={draft ? 'read' : 'empty'}>
            <Field label={t('documentTitle')}><input name="title" required maxLength={200} defaultValue={draft?.title ?? ''} /></Field>
            <Field label={t('kind')}><select name="kind" defaultValue={draft?.kind ?? undefined}>{documentKinds.map((k) => <option key={k} value={k}>{t(`document.${k}`)}</option>)}</select></Field>
            <Field label={t('expiresOn')}><input name="expiresOn" type="date" defaultValue={draft?.endsOn ?? ''} /></Field>
          </Fragment>
          {isHr && me.employmentId !== id && <label className="check"><input type="checkbox" name="isShared" value="true" /> {t('isShared')}</label>}
        </FormDialog>
      )}
      {removing && (
        <FormDialog title={removing.title} submit={t('remove')} onClose={() => setRemoving(undefined)} error={remove.error} busy={remove.isPending} onSubmit={() => remove.mutate(removing)}>
          <p className="wide">{t('removeDocument')}</p>
        </FormDialog>
      )}
    </Card>
  );
}

/** What is still open between somebody and the company. It matters on the last day. */
function Clearance({ id, isHr }: { id: string; isHr: boolean }) {
  const { t } = useI18n();
  const points = useApi<OpenPoint[]>(`/employees/${id}/clearance`);
  return (
    <Card title={t('asset.clearance')}>
      <Loaded query={points}>{(list) => list.length === 0 ? <p><span className="status good">{t('asset.clear')}</span></p> : (
        <ul className="requests">{list.map((p, i) => <li key={i}><b>{t(`asset.point.${p.kind}`)}</b><span>{p.name}</span>{isHr && p.link && <Link to={p.link}>{t('open')}</Link>}</li>)}</ul>
      )}</Loaded>
    </Card>
  );
}

function HistoryTab({ employee: e }: { employee: Employee }) {
  const { t, date, label } = useI18n();
  return (
    <Card title={t('history')}>
      <p className="hint">{t('historyNote')}</p>
      <div className="scroll">
        <table>
          <thead><tr>{(['from', 'to', 'event', 'reason', 'position', 'department', 'grade', 'manager'] as const).map((h) => <th key={h}>{t(h)}</th>)}</tr></thead>
          <tbody>
            {e.history.map((a) => (
              <tr key={a.effectiveFrom}>
                <td>{date(a.effectiveFrom)}</td><td>{a.effectiveTo ? date(a.effectiveTo) : t('today')}</td><td>{t(a.event)}</td>
                <td>{label(`reason.${a.reasonCode}`, a.reasonCode)}</td><td>{a.position}</td><td>{a.department}</td><td>{a.grade}</td><td>{a.manager ?? '–'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {e.events.length > 0 && (
        <>
          <h3>{t('employmentEvents')}</h3>
          <ul className="requests">
            {e.events.map((x) => <li key={x.requestId}><b>{t(x.event)}</b><span>{date(x.date)}{x.noticeOn && ` · ${t('noticeOn')}: ${date(x.noticeOn)}`}{x.until && ` · ${t('until', { date: date(x.until) })}`} · {label(`reason.${x.reasonCode}`, x.reasonCode)}</span></li>)}
          </ul>
        </>
      )}
    </Card>
  );
}
