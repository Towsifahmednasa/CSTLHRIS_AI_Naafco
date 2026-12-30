import { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type Department, type Due, type EmployeePage, type EmployeeStatus, type EmploymentType, type Grade, type Holders, type Me, type Position, type Reason } from '../api';
import { useI18n } from '../i18n';
import { Face } from '../Shell';
import { SavedViews } from '../views';
import { behind, reportLink } from './Builder';
import { Card, Field, FormDialog, Loaded, Page, PersonPicker, today, useDelayed, useMessage, useSend, type Choice } from '../ui';

const pageSize = 25;
const filterNames = ['search', 'positionId', 'departmentId', 'gradeId', 'managerId', 'noManager', 'employmentType', 'status', 'hiredFrom', 'hiredTo', 'sort'] as const;
const statuses: EmployeeStatus[] = ['Probation', 'Employed', 'Leaving', 'Left', 'NotStarted'];
export const employmentTypes: EmploymentType[] = ['Permanent', 'FixedTerm', 'Temporary', 'Intern'];

export function Employees({ me, isPart, canHire }: { me: Me; isPart: boolean; canHire: boolean }) {
  const { t, n, date } = useI18n();
  // The filters live in the address, so a filtered list can be bookmarked or sent to a colleague.
  const [params, setParams] = useSearchParams();
  const [importing, setImporting] = useState(false);
  const [chosen, setChosen] = useState<Choice[]>([]);
  const mayWrite = me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead') && !me.off.includes('documents');
  const mayTrain = me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead' || r === 'TrainingManager') && !me.off.includes('training');
  const mayPick = mayWrite || mayTrain;
  const filters = Object.fromEntries(filterNames.map((k) => [k, params.get(k) ?? ''])) as Record<(typeof filterNames)[number], string>;
  const { search, positionId, departmentId, gradeId, managerId, noManager, employmentType, status, hiredFrom, hiredTo, sort } = filters;
  const [manager, setManager] = useState<Choice | null>(null);
  const page = Number(params.get('page')) || 1;
  const set = (values: Record<string, string>) => {
    const next = { ...filters, ...values };
    setParams(Object.entries(next).filter(([, value]) => value), { replace: true });
  };
  const query = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  const typed = useDelayed(search);
  if (typed) query.set('search', typed);
  for (const [key, value] of Object.entries({ positionId, departmentId, gradeId, managerId, noManager, employmentType, status, hiredFrom, hiredTo })) if (value) query.set(key, value);
  // Such as "Name", or "-Name" for the other way round.
  if (sort) { query.set('sort', sort.replace('-', '')); query.set('descending', String(sort.startsWith('-'))); }
  const employees = useApi<EmployeePage>(`/employees?${query}`);
  const departments = useApi<Department[]>('/organization/departments');
  const grades = useApi<Grade[]>('/organization/grades');
  const positions = useApi<Position[]>('/organization/positions');
  // After a reload or from a kept filter only the id is known. Everybody in the list has this manager, so the name stands there.
  const managerName = manager?.id === managerId ? manager.name : employees.data?.items.find((e) => e.managerId === managerId)?.manager;
  return (
    <Page title={t('employees')} note={employees.data && n(employees.data.total)}
      actions={me.roles.includes('HrAdmin') && (
        <>
          <Link className="button" to="/employees/exits">{t('exit.report')}</Link>
          {!me.off.includes('analytics') && <Link className="button" to={reportLink(behind.peopleList)}>{t('ana.tab.build')}</Link>}
          <button onClick={() => setImporting(true)}>{t('importExcel')}</button>
          <Link className="button primary" to="/employees/new">{t('newEmployee')}</Link>
        </>
      ) || canHire && <Link className="button primary" to="/employees/new">{t('newEmployee')}</Link>}>
      {(isPart || me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead')) && <DueSoon />}
      <Card>
        <div className="filters">
          <Field label={t('nameOrId')}><input type="search" value={search} onChange={(e) => set({ search: e.target.value })} /></Field>
          <Field label={t('position')}>
            <select value={positionId} onChange={(e) => set({ positionId: e.target.value })}>
              <option value="">{t('all')}</option>{positions.data?.map((p) => <option key={p.id} value={p.id}>{p.title} · {p.code}</option>)}
            </select>
          </Field>
          <Field label={t('department')}>
            <select value={departmentId} onChange={(e) => set({ departmentId: e.target.value })}>
              <option value="">{t('all')}</option>{departments.data?.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
            </select>
          </Field>
          <Field label={t('grade')}>
            <select value={gradeId} onChange={(e) => set({ gradeId: e.target.value })}>
              <option value="">{t('all')}</option>{grades.data?.map((g) => <option key={g.id} value={g.id}>{g.code} · {g.name}</option>)}
            </select>
          </Field>
          <Field label={t('state')}>
            <select value={status} onChange={(e) => set({ status: e.target.value })}>
              <option value="">{t('allEmployed')}</option>{statuses.map((s) => <option key={s} value={s}>{t(`status.${s}`)}</option>)}
            </select>
          </Field>
          <Field label={t('employmentType')}>
            <select value={employmentType} onChange={(e) => set({ employmentType: e.target.value })}>
              <option value="">{t('all')}</option>{employmentTypes.map((x) => <option key={x} value={x}>{t(x)}</option>)}
            </select>
          </Field>
          <Field label={t('lms.hiredFrom')}><input type="date" value={hiredFrom} max={hiredTo || undefined} onChange={(e) => set({ hiredFrom: e.target.value })} /></Field>
          <Field label={t('lms.hiredTo')}><input type="date" value={hiredTo} min={hiredFrom || undefined} onChange={(e) => set({ hiredTo: e.target.value })} /></Field>
          <PersonPicker label={t('manager')} value={managerId ? { id: managerId, name: managerName ?? '…' } : null} disabled={!!noManager}
            onChange={(choice) => { setManager(choice); set({ managerId: choice?.id ?? '' }); }} />
          <label className="check"><input type="checkbox" checked={!!noManager} onChange={(e) => set({ noManager: e.target.checked ? 'true' : '', managerId: '' })} /> {t('noManager')}</label>
          <button className="link" onClick={() => setParams({}, { replace: true })}>{t('clear')}</button>
        </div>
        <SavedViews list="employees" now={new URLSearchParams(Object.entries(filters).filter(([, v]) => v)).toString()} onOpen={(filters) => setParams(new URLSearchParams(filters), { replace: true })} />
        {chosen.length > 0 && (
          <div className="chosen-bar">
            <b>{t('many.chosen', { n: chosen.length })}</b><button className="link" onClick={() => setChosen([])}>{t('many.none')}</button>
            <span className="actions">
              {mayWrite && <Link className="button" to="/documents-admin?tab=letters" state={{ people: chosen }}>{t('letter.send')}</Link>}
              {mayTrain && <Link className="button" to="/training-admin?tab=assignments" state={{ people: chosen }}>{t('many.train')}</Link>}
            </span>
          </div>
        )}
        <Loaded query={employees}>{(list) => {
          const pages = Math.max(1, Math.ceil(list.total / pageSize));
          return list.items.length === 0 ? <p className="empty">{t('nobodyFound')}</p> : (
            <>
              <div className="scroll">
                <table>
                  <thead><tr>{mayPick && <th><input type="checkbox" aria-label={t('many.page')} title={t('many.page')} checked={list.items.every((e) => chosen.some((c) => c.id === e.id))}
                    onChange={(ev) => setChosen([...chosen.filter((c) => !list.items.some((e) => e.id === c.id)), ...(ev.target.checked ? list.items.map((e) => ({ id: e.id, name: e.fullName })) : [])])} /></th>}{(['employeeNo', 'name', 'position', 'department', 'grade', 'manager', 'hireDate'] as const).map((h) => {
                    const by = { employeeNo: 'Number', name: 'Name', hireDate: 'HireDate' }[h as string];
                    const way = !by ? undefined : sort === by || (by === 'Number' && !sort) ? 'ascending' : sort === `-${by}` ? 'descending' : undefined;
                    return <th key={h} aria-sort={way}>{by ? <button className="sort" title={t('sortBy', { name: t(h) })} onClick={() => set({ sort: way === 'ascending' ? `-${by}` : by })}>{t(h)}{way && (way === 'ascending' ? ' ↑' : ' ↓')}</button> : t(h)}</th>;
                  })}</tr></thead>
                  <tbody>
                    {list.items.map((e) => (
                      <tr key={e.id}>
                        {mayPick && <td><input type="checkbox" aria-label={`${t('choose')}: ${e.fullName}`} checked={chosen.some((c) => c.id === e.id)} onChange={(ev) => setChosen(ev.target.checked ? [...chosen, { id: e.id, name: e.fullName }] : chosen.filter((c) => c.id !== e.id))} /></td>}
                        <td>{e.employeeNo}</td><td><span className="person"><Face id={e.id} name={e.fullName} photoId={e.photoId} /><Link to={`/employees/${e.id}`}>{e.fullName}</Link></span>{e.lastDay && <small> · {t('until', { date: date(e.lastDay) })}</small>}</td><td>{e.position}</td>
                        <td>{e.department}</td><td>{e.grade}</td><td>{e.manager ?? '–'}</td><td>{date(e.hireDate)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              {pages > 1 && (
                <div className="actions end">
                  <span>{t('pageOf', { page, pages })}</span>
                  <button disabled={page <= 1} onClick={() => set({ page: String(page - 1) })}>{t('previous')}</button>
                  <button disabled={page >= pages} onClick={() => set({ page: String(page + 1) })}>{t('next')}</button>
                </div>
              )}
            </>
          );
        }}</Loaded>
      </Card>
      {importing && <ImportDialog onClose={() => setImporting(false)} />}
    </Page>
  );
}

/** Ends of probations, contracts, documents and employments in the next 60 days, and those already past. */
function DueSoon() {
  const { t, n, date } = useI18n();
  const due = useApi<Due[]>('/employees/due');
  if (!due.data?.length) return null;
  return (
    <details className="card">
      <summary><b>{t('dueSoon')}</b> <span className="status wait">{n(due.data.length)}</span></summary>
      <ul className="requests">
        {due.data.map((d, i) => (
          <li key={i}><Link to={`/employees/${d.employmentId}${d.kind === 'Document' ? '?tab=documents' : d.kind === 'Paper' ? '?tab=personal' : ''}`}>{d.fullName}</Link><span>{t(`due.${d.kind}`)}{d.title && `: ${d.title}`}</span>
            <span className={`status ${d.date < today() ? 'bad' : 'wait'}`}>{date(d.date)}</span></li>
        ))}
      </ul>
    </details>
  );
}

type ImportResult = { rows: number; isSaved: boolean; problems: { row: number; column: string | null; code: string; message: string }[] };

function ImportDialog({ onClose }: { onClose: () => void }) {
  const { t, n, label } = useI18n();
  const message = useMessage();
  const [file, setFile] = useState<File>();
  const send = useSend(({ save }: { save: boolean }) => {
    const form = new FormData();
    form.set('file', file!);
    form.set('save', String(save));
    return api.post<ImportResult>('/employees/import', form);
  }, (result) => {
    if (result.isSaved) {
      message(t('imported', { n: result.rows }));
      onClose();
    }
  });
  const result = send.data;
  const isClean = !!result && result.problems.length === 0 && result.rows > 0;
  return (
    <FormDialog title={t('importExcel')} submit={isClean ? t('importNow', { n: result.rows }) : t('checkFile')} onClose={onClose} error={send.error} busy={send.isPending || !file}
      onSubmit={() => send.mutate({ save: isClean })}>
      <p className="wide">{t('importNote')} <button type="button" className="link" onClick={() => download('/employees/import-template', 'employees.xlsx')}>{t('getTemplate')}</button></p>
      <Field label={t('excelFile')}><input type="file" required accept=".xlsx"
        onClick={(e) => { e.currentTarget.value = ''; setFile(undefined); send.reset(); }} onChange={(e) => { setFile(e.target.files?.[0]); send.reset(); }} /></Field>
      {isClean && <p className="wide"><span className="status good">{t('fileIsClean', { n: result.rows })}</span></p>}
      {result && result.rows + result.problems.length === 0 && <p className="wide">{t('fileIsEmpty')}</p>}
      {result && result.problems.length > 0 && (
        <ul className="requests wide">
          {result.problems.map((p, i) => <li key={i}><b>{t('row', { n: n(p.row) })}</b><span>{[p.column, label(`error.${p.code}`, p.message)].filter(Boolean).join(': ')}</span></li>)}
        </ul>
      )}
    </FormDialog>
  );
}

/** Also for somebody who comes back: then the person is known already. */
export function HireDialog({ onClose, rehire }: { onClose: () => void; rehire?: { id: string; name: string } }) {
  const { t, label } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const [manager, setManager] = useState<Choice | null>(null);
  const reasons = useApi<Reason[]>('/event-reasons');
  const send = useSend((body: object) => api.post<{ id: string }>(rehire ? `/employees/${rehire.id}/rehire` : '/employees', body), ({ id }) => {
    message(t('saved'));
    onClose();
    navigate(`/employees/${id}`);
  });
  const [type, setType] = useState<EmploymentType>('Permanent');
  const submit = (form: FormData) => send.mutate({
    fullName: rehire?.name,
    ...Object.fromEntries([...form].map(([key, value]) => [key, value || null])), managerId: manager?.id ?? null, probationMonths: Number(form.get('probationMonths')),
  });
  return (
    <FormDialog title={rehire ? `${t('Rehire')}: ${rehire.name}` : t('newEmployee')} submit={t('save')} onSubmit={submit} onClose={onClose} error={send.error} busy={send.isPending}>
      <Field label={t('employeeNo')}><input name="employeeNo" required maxLength={200} /></Field>
      {!rehire && (
        <>
          <Field label={t('fullName')}><input name="fullName" required maxLength={200} /></Field>
          <Field label={t('fullNameBn')}><input name="fullNameBn" lang="bn" maxLength={200} /></Field>
          <Field label={t('email')}><input name="email" type="email" maxLength={200} /></Field>
          <Field label={t('phone')}><input name="phone" type="tel" maxLength={50} /></Field>
        </>
      )}
      <PositionField name="positionId" label={t('position')} />
      <PersonPicker label={t('manager')} value={manager} onChange={setManager} />
      <Field label={t('hireDate')}><input name="hireDate" type="date" required defaultValue={today()} /></Field>
      <Field label={t('employmentType')}>
        <select name="employmentType" value={type} onChange={(e) => setType(e.target.value as EmploymentType)}>{employmentTypes.map((x) => <option key={x} value={x}>{t(x)}</option>)}</select>
      </Field>
      {type !== 'Permanent' && <Field label={t('contractUntil')}><input name="contractUntil" type="date" required={type === 'FixedTerm'} /></Field>}
      <Field label={t('probationMonths')}><input name="probationMonths" type="number" required min={0} max={36} defaultValue={6} /></Field>
      <Field label={t('reason')}>
        <select name="reasonCode" required>
          <option value="">{t('choose')}</option>
          {reasons.data?.filter((r) => r.event === 'Hire').map((r) => <option key={r.code} value={r.code}>{label(`reason.${r.code}`, r.name)}</option>)}
        </select>
      </Field>
    </FormDialog>
  );
}

export function PositionField({ name, label, value, onChange }: { name: string; label: string; value?: string; onChange?: (id: string) => void }) {
  const { t } = useI18n();
  const positions = useApi<Position[]>('/organization/positions');
  const me = useApi<Me>('/me');
  const holders = useApi<Holders[]>('/position-holders', !!me.data?.roles.some((r) => r !== 'Administrator'));
  const free = (p: Position) => Math.max(0, p.approvedHeadcount - (holders.data?.find((h) => h.positionId === p.id)?.taken ?? 0));
  return (
    <Field label={label}>
      <select name={name} required value={value} onChange={onChange && ((event) => onChange(event.target.value))}>
        <option value="">{t('choose')}</option>
        {positions.data?.filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{[p.title, p.department, p.grade, holders.data && t('seatsFree', { n: free(p) })].filter(Boolean).join(' · ')}</option>)}
      </select>
    </Field>
  );
}
