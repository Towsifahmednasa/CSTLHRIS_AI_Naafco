import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, download, useApi, type Department, type EventType, type Grade, type Holders, type ListEntry, type ListKind, type Me, type OrgDetail, type Planned, type PlanLine, type Position, type PositionData, type Reason, type UnitData, type UnitKind } from '../api';
import { useI18n } from '../i18n';
import { MoreInputs, readMore } from '../more';
import { Card, ErrorNote, Field, FormDialog, Loaded, Page, Tabs, today, useMessage, useSend } from '../ui';
import { vacancies } from './Home';
import { OrgDraft } from './OrgDraft';

export const unitKinds: UnitKind[] = ['Company', 'LegalEntity', 'BusinessUnit', 'Division', 'Department', 'Section'];
const listKinds: ListKind[] = ['Location', 'CostCentre', 'JobFamily'];
const events: EventType[] = ['Hire', 'Transfer', 'Promotion', 'ManagerChange', 'Confirmation', 'ProbationExtension', 'Separation'];
const tabs = ['chart', 'units', 'positions', 'plan', 'draft', 'lists'] as const;

type Editing = { kind: 'unit' | 'position' | 'grade' | 'list' | 'reason'; id?: string };

/** Everything the dialogs choose from, loaded once for the page. */
type Data = { units: Department[]; jobs: Position[]; grades: Grade[]; lists: ListEntry[]; held: Map<string, number>; holders: Holders[] };

export function Organisation({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const [editing, setEditing] = useState<Editing>();
  const [importing, setImporting] = useState(false);
  const units = useApi<Department[]>('/organization/departments');
  const grades = useApi<Grade[]>('/organization/grades');
  const positions = useApi<Position[]>('/organization/positions');
  const holders = useApi<Holders[]>('/position-holders');
  const lists = useApi<ListEntry[]>('/organization/lists');
  const canEdit = me.roles.includes('HrAdmin');
  const shownTabs = tabs.filter((x) => x !== 'draft' || canEdit);
  const tab = shownTabs.find((x) => x === params.get('tab')) ?? 'chart';
  const add = (kind: Editing['kind'], text: string, primary = false) => <button className={primary ? 'primary' : ''} onClick={() => setEditing({ kind })}>{text}</button>;
  return (
    <Page title={t('organisation')} note={me.company} actions={canEdit && <><button onClick={() => setImporting(true)}>{t('importExcel')}</button>{
      tab === 'positions' ? add('position', t('addPosition'), true)
        : tab === 'lists' ? <>{add('grade', t('addGrade'))}{add('reason', t('addReason'))}{add('list', t('addEntry'), true)}</>
        : tab !== 'plan' && tab !== 'draft' && add('unit', t('addUnit'), true)
    }</>}>
      {importing && <ImportDialog onClose={() => setImporting(false)} />}
      <Tabs names={shownTabs.map((x) => [x, t(`org.${x}`)])} current={tab} onChange={(next) => setParams(next === 'chart' ? {} : { tab: next }, { replace: true })} />
      <Loaded query={units}>{(u) => <Loaded query={positions}>{(jobs) => <Loaded query={holders}>{(h) => <Loaded query={grades}>{(g) => <Loaded query={lists}>{(l) => {
        const data: Data = { units: u, jobs, grades: g, lists: l, holders: h, held: new Map(h.map((x) => [x.positionId, x.today])) };
        return (
          <>
            {tab === 'chart' && <Chart data={data} />}
            {tab === 'units' && <Units data={data} open={(id) => setEditing({ kind: 'unit', id })} />}
            {tab === 'positions' && <Positions data={data} open={(id) => setEditing({ kind: 'position', id })} />}
            {tab === 'plan' && <Plan data={data} canEdit={canEdit} />}
            {tab === 'draft' && <OrgDraft units={u} jobs={jobs} held={data.held} />}
            {tab === 'lists' && <Lists data={data} open={canEdit ? setEditing : undefined} />}
            {editing && <Editor key={editing.kind + editing.id} editing={editing} data={data} canEdit={canEdit} onClose={() => setEditing(undefined)} />}
          </>
        );
      }}</Loaded>}</Loaded>}</Loaded>}</Loaded>}</Loaded>
    </Page>
  );
}

const peopleIn = (jobs: Position[], held: Map<string, number>, unit: string) =>
  jobs.filter((p) => p.departmentId === unit).reduce((sum, p) => sum + (held.get(p.id) ?? 0), 0);

function Chart({ data: { units, jobs, held, holders } }: { data: Data }) {
  const { t, n, date } = useI18n();
  const [asOf, setAsOf] = useState(today());
  const then = useApi<Department[]>(`/organization/departments?asOf=${asOf}`, asOf !== '' && asOf !== today());
  const planned = useApi<Planned[]>('/organization/planned');
  const shown = ((asOf === today() ? units : then.data) ?? []).filter((d) => d.isActive);
  const perUnit = units.map((d) => ({ ...d, people: peopleIn(jobs, held, d.id) })).filter((d) => d.isActive);
  const busy = perUnit.filter((d) => d.people > 0);
  const most = Math.max(1, ...busy.map((d) => d.people));
  const people = [...held.values()].reduce((a, b) => a + b, 0);
  return (
    <>
      <div className="kpis">
        {([['approvedPositions', jobs.filter((p) => p.isActive).reduce((sum, p) => sum + p.approvedHeadcount, 0)],
          ['filled', people], ['vacant', vacancies(jobs, holders)]] as const).map(([key, value]) => (
          <div key={key} className="card"><span>{t(key)}</span><strong>{n(value)}</strong></div>
        ))}
      </div>
      {!!planned.data?.length && (
        <Card title={t('plannedChanges')}>
          <ul className="requests">
            {planned.data.map((p) => (
              <li key={p.subjectId}><b>{p.name}</b><span>{p.code} · {t('fromDate', { date: date(p.effectiveFrom) })} · {p.madeByName}</span>{p.problem && <Problem code={p.problem} />}</li>
            ))}
          </ul>
        </Card>
      )}
      <div className="columns">
        <Card title={t('chart')} actions={<Field label={t('asOf')}><input type="date" required value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>}>
          <ErrorNote error={then.error} />
          <Tree units={shown.map((d) => ({ ...d, people: asOf === today() ? peopleIn(jobs, held, d.id) : undefined }))} parent={null} />
        </Card>
        <Card title={t('byDepartment')}>
          <ul className="bars">
            {busy.map((d) => <li key={d.id}><span>{d.name}</span><i style={{ inlineSize: `${(d.people / most) * 100}%` }} /><b>{n(d.people)}</b></li>)}
          </ul>
        </Card>
      </div>
    </>
  );
}

function Problem({ code }: { code: string }) {
  const { label } = useI18n();
  return <span className="status bad">{label(`error.${code}`, code)}</span>;
}

function Tree({ units, parent }: { units: (Department & { people?: number })[]; parent: string | null }) {
  const { t, n } = useI18n();
  const known = new Set(units.map((d) => d.id));
  // A unit whose parent is closed stands at the top, so that nobody disappears from the chart.
  const below = units.filter((d) => (parent === null ? d.parentId === null || !known.has(d.parentId) : d.parentId === parent));
  if (below.length === 0) return null;
  return (
    <ul className="tree">
      {below.map((d) => (
        <li key={d.id}><span>{d.name} {d.people !== undefined && <b>{n(d.people)}</b>} <small>{t(d.kind)}</small></span><Tree units={units} parent={d.id} /></li>
      ))}
    </ul>
  );
}

function Table({ heads, children }: { heads: string[]; children: ReactNode }) {
  return (
    <Card><div className="scroll"><table><thead><tr>{heads.map((h, i) => <th key={i}>{h}</th>)}</tr></thead><tbody>{children}</tbody></table></div></Card>
  );
}

function Units({ data: { units, jobs, lists, held }, open }: { data: Data; open: (id: string) => void }) {
  const { t, n } = useI18n();
  const item = new Map(lists.map((l) => [l.id, l.name]));
  const job = new Map(jobs.map((p) => [p.id, p.title]));
  const unit = new Map(units.map((d) => [d.id, d.name]));
  return (
    <Table heads={[t('code'), t('name'), t('kind'), t('parentUnit'), t('headPosition'), t('Location'), t('CostCentre'), t('filled')]}>
      {units.map((d) => (
        <tr key={d.id}>
          <td>{d.code}</td><td><button className="link" onClick={() => open(d.id)}>{d.name}</button> {!d.isActive && <span className="status">{t('Closed')}</span>}</td><td>{t(d.kind)}</td>
          <td>{unit.get(d.parentId ?? '') ?? '–'}</td><td>{job.get(d.headPositionId ?? '') ?? '–'}</td><td>{item.get(d.locationId ?? '') ?? '–'}</td>
          <td>{item.get(d.costCentreId ?? '') ?? '–'}</td><td>{n(peopleIn(jobs, held, d.id))}</td>
        </tr>
      ))}
    </Table>
  );
}

function Positions({ data: { jobs, lists, held }, open }: { data: Data; open: (id: string) => void }) {
  const { t, n } = useI18n();
  const item = new Map(lists.map((l) => [l.id, l.name]));
  const job = new Map(jobs.map((p) => [p.id, p.title]));
  return (
    <Table heads={[t('code'), t('position'), t('department'), t('grade'), t('JobFamily'), t('reportsTo'), t('approvedPositions'), t('filled')]}>
      {jobs.map((p) => (
        <tr key={p.id}>
          <td>{p.code}</td><td><button className="link" onClick={() => open(p.id)}>{p.title}</button> {!p.isActive && <span className="status">{t('Closed')}</span>}</td>
          <td>{p.department}</td><td>{p.grade}</td><td>{item.get(p.jobFamilyId ?? '') ?? '–'}</td><td>{job.get(p.reportsToId ?? '') ?? '–'}</td>
          <td>{n(p.approvedHeadcount)}</td><td>{n(held.get(p.id) ?? 0)}</td>
        </tr>
      ))}
    </Table>
  );
}

function Plan({ data: { jobs, held }, canEdit }: { data: Data; canEdit: boolean }) {
  const { t, n } = useI18n();
  const now = new Date().getFullYear();
  const [year, setYear] = useState(now + 1);
  const lines = useApi<PlanLine[]>(`/organization/plan/${year}`);
  const open = jobs.filter((p) => p.isActive);
  return (
    <>
      <div className="year"><Field label={t('year')}>
        <select value={year} onChange={(e) => setYear(Number(e.target.value))}>{[now, now + 1, now + 2, now + 3].map((y) => <option key={y}>{y}</option>)}</select>
      </Field></div>
      <p className="hint">{t('planNote')}</p>
      <Loaded query={lines}>{(plan) => {
        const planned = new Map(plan.map((l) => [l.positionId, l]));
        const total = open.reduce((sum, p) => sum + (planned.get(p.id)?.headcount ?? p.approvedHeadcount), 0);
        return (
          <>
            <div className="kpis">
              {([['filled', open.reduce((s, p) => s + (held.get(p.id) ?? 0), 0)], ['approvedPositions', open.reduce((s, p) => s + p.approvedHeadcount, 0)], ['plannedPeople', total]] as const)
                .map(([key, value]) => <div key={key} className="card"><span>{t(key)}</span><strong>{n(value)}</strong></div>)}
            </div>
            <Table heads={[t('position'), t('department'), t('filled'), t('approvedPositions'), t('plannedPeople'), t('toHire'), t('note')]}>
              {open.map((p) => <PlanRow key={`${year}${p.id}`} year={year} job={p} line={planned.get(p.id)} filled={held.get(p.id) ?? 0} canEdit={canEdit} />)}
            </Table>
          </>
        );
      }}</Loaded>
    </>
  );
}

function PlanRow({ year, job, line, filled, canEdit }: { year: number; job: Position; line?: PlanLine; filled: number; canEdit: boolean }) {
  const { t, n } = useI18n();
  const [headcount, setHeadcount] = useState(String(line?.headcount ?? ''));
  const [note, setNote] = useState(line?.note ?? '');
  const save = useSend(() => api.put(`/organization/plan/${year}/${job.id}`, { headcount: Number(headcount), note }));
  const changed = headcount !== '' && (Number(headcount) !== line?.headcount || note.trim() !== (line?.note ?? ''));
  const goal = line?.headcount ?? job.approvedHeadcount;
  // Saved on leaving the field, as in a spreadsheet.
  const leave = () => changed && !save.isPending && save.mutate(undefined);
  return (
    <tr>
      <td>{job.title}</td><td>{job.department}</td><td>{n(filled)}</td><td>{n(job.approvedHeadcount)}</td>
      <td><input className="number" type="number" min={0} max={100000} disabled={!canEdit} aria-label={t('plannedPeople')} placeholder={String(job.approvedHeadcount)}
        value={headcount} onChange={(e) => setHeadcount(e.target.value)} onBlur={leave} /></td>
      <td>{n(Math.max(0, goal - filled))}</td>
      <td><input disabled={!canEdit} aria-label={t('note')} maxLength={200} value={note} onChange={(e) => setNote(e.target.value)} onBlur={leave} /><ErrorNote error={save.error} /></td>
    </tr>
  );
}

function Lists({ data: { grades, lists }, open }: { data: Data; open?: (editing: Editing) => void }) {
  const { t, n, label } = useI18n();
  const reasons = useApi<Reason[]>('/event-reasons');
  const name = (kind: Editing['kind'], id: string, text: string) => (open ? <button className="link" onClick={() => open({ kind, id })}>{text}</button> : text);
  return (
    <>
      {listKinds.map((kind) => (
        <Card key={kind} title={t(`lists.${kind}`)}>
          {lists.every((l) => l.kind !== kind) ? <p className="hint">{t('listEmpty')}</p> : (
            <ul className="requests">
              {lists.filter((l) => l.kind === kind).map((l) => <li key={l.id}>{name('list', l.id, l.name)}<span>{l.code}</span>{!l.isActive && <span className="status">{t('Closed')}</span>}</li>)}
            </ul>
          )}
        </Card>
      ))}
      <Card title={t('grades')}>
        <ul className="requests">{grades.map((g) => <li key={g.id}>{name('grade', g.id, g.name)}<span>{g.code} · {t('rankIs', { n: n(g.rank) })}</span></li>)}</ul>
      </Card>
      <Card title={t('reasons')}>
        <ul className="requests">{reasons.data?.map((r) => <li key={r.id}>{name('reason', r.id, label(`reason.${r.code}`, r.name))}<span>{t(r.event)} · {r.code}</span></li>)}</ul>
      </Card>
    </>
  );
}

function Editor({ editing: { kind, id }, data, canEdit, onClose }: { editing: Editing; data: Data; canEdit: boolean; onClose: () => void }) {
  const unit = useApi<OrgDetail<UnitData>>(`/organization/departments/${id}`, kind === 'unit' && !!id);
  const position = useApi<OrgDetail<PositionData>>(`/organization/positions/${id}`, kind === 'position' && !!id);
  if (kind === 'unit') return id && !unit.data ? <ErrorNote error={unit.error} /> : <UnitDialog detail={unit.data} data={data} canEdit={canEdit} onClose={onClose} />;
  if (kind === 'position') return id && !position.data ? <ErrorNote error={position.error} /> : <PositionDialog detail={position.data} data={data} canEdit={canEdit} onClose={onClose} />;
  return <EntryDialog kind={kind} id={id} data={data} onClose={onClose} />;
}

const orNull = (value: FormDataEntryValue | null) => value || null;

function Choose({ name, value, options, required }: { name: string; value?: string | null; options: { id: string; name: string }[]; required?: boolean }) {
  const { t } = useI18n();
  return (
    <select name={name} required={required} defaultValue={value ?? ''}>
      <option value="">{t(required ? 'choose' : 'notChosen')}</option>{options.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
    </select>
  );
}

/** The part that units and positions share: from which day, what is planned, and how it was before. */
function OrgDialog<T extends { isActive: boolean }>({ path, title, detail, canEdit, read, describe, onClose, children }: {
  path: string; title: string; detail?: OrgDetail<T>; canEdit: boolean; read: (form: FormData) => Omit<T, 'isActive'>; describe: (data: T) => string; onClose: () => void; children: ReactNode;
}) {
  const { t, date } = useI18n();
  const message = useMessage();
  const done = () => { message(t('saved')); onClose(); };
  const send = useSend(({ form }: { form: FormData }) => detail
    ? api.post(`${path}/${detail.id}/changes`, { data: { ...read(form), isActive: !form.has('isClosed') }, effectiveFrom: form.get('effectiveFrom') })
    : api.post(path, { ...read(form), code: form.get('code'), effectiveFrom: form.get('effectiveFrom') }), done);
  const cancel = useSend(() => api.post(`${path}/${detail!.id}/cancel-planned`, {}), done);
  const planned = detail?.versions.find((v) => v.isPlanned);
  return (
    <FormDialog title={title} submit={canEdit && !planned ? t('save') : undefined} onSubmit={(form) => send.mutate({ form })} onClose={onClose} error={send.error ?? cancel.error} busy={send.isPending}>
      {planned && (
        <div className="notice wide">
          <p>{t('plannedFrom', { date: date(planned.effectiveFrom), name: planned.madeByName })}: {describe(planned.data)}</p>
          {planned.problem && <Problem code={planned.problem} />}
          {canEdit && <button type="button" disabled={cancel.isPending} onClick={() => cancel.mutate(undefined)}>{t('takeBack')}</button>}
        </div>
      )}
      {!detail && <Field label={t('code')}><input name="code" required maxLength={200} /></Field>}
      {children}
      <Field label={t('effectiveDate')}><input name="effectiveFrom" type="date" required defaultValue={today()} max={detail ? undefined : today()} /></Field>
      {detail && <label className="check"><input type="checkbox" name="isClosed" defaultChecked={!detail.data.isActive} /> {t('Closed')}</label>}
      {detail && detail.versions.length > 0 && (
        <details className="wide"><summary>{t('history')}</summary>
          <ul className="requests">{detail.versions.map((v, i) => (
            <li key={i}><b>{v.effectiveFrom.startsWith('0001') ? t('fromTheStart') : date(v.effectiveFrom)}</b><span>{describe(v.data)} · {v.madeByName}</span></li>
          ))}</ul>
        </details>
      )}
    </FormDialog>
  );
}

function UnitDialog({ detail, data: { units, jobs, lists }, canEdit, onClose }: { detail?: OrgDetail<UnitData>; data: Data; canEdit: boolean; onClose: () => void }) {
  const { t } = useI18n();
  const d = detail?.data;
  const entries = (kind: ListKind, value?: string | null) => lists.filter((l) => l.kind === kind && (l.isActive || l.id === value));
  return (
    <OrgDialog<UnitData> path="/organization/departments" title={detail ? `${detail.code} · ${d!.name}` : t('addUnit')} detail={detail} canEdit={canEdit} onClose={onClose}
      describe={(v) => [v.name, t(v.kind), units.find((u) => u.id === v.parentId)?.name, !v.isActive && t('Closed')].filter(Boolean).join(' · ')}
      read={(form) => ({
        name: String(form.get('name')), nameBn: String(form.get('nameBn')), kind: form.get('kind') as UnitKind, parentId: orNull(form.get('parentId')) as string | null,
        locationId: orNull(form.get('locationId')) as string | null, costCentreId: orNull(form.get('costCentreId')) as string | null, headPositionId: orNull(form.get('headPositionId')) as string | null,
      })}>
      <Field label={t('nameEn')}><input name="name" required maxLength={200} defaultValue={d?.name} /></Field>
      <Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={200} defaultValue={d?.nameBn ?? ''} /></Field>
      <Field label={t('kind')}><select name="kind" defaultValue={d?.kind ?? 'Department'}>{unitKinds.map((k) => <option key={k} value={k}>{t(k)}</option>)}</select></Field>
      <Field label={t('parentUnit')}><Choose name="parentId" value={d?.parentId} options={units.filter((u) => u.isActive && u.id !== detail?.id)} /></Field>
      <Field label={t('headPosition')}><Choose name="headPositionId" value={d?.headPositionId} options={jobs.filter((p) => p.isActive).map((p) => ({ id: p.id, name: `${p.title} · ${p.department}` }))} /></Field>
      <Field label={t('Location')}><Choose name="locationId" value={d?.locationId} options={entries('Location', d?.locationId)} /></Field>
      <Field label={t('CostCentre')}><Choose name="costCentreId" value={d?.costCentreId} options={entries('CostCentre', d?.costCentreId)} /></Field>
    </OrgDialog>
  );
}

function PositionDialog({ detail, data: { units, jobs, grades, lists }, canEdit, onClose }: { detail?: OrgDetail<PositionData>; data: Data; canEdit: boolean; onClose: () => void }) {
  const { t, n } = useI18n();
  const d = detail?.data;
  return (
    <OrgDialog<PositionData> path="/organization/positions" title={detail ? `${detail.code} · ${d!.title}` : t('addPosition')} detail={detail} canEdit={canEdit} onClose={onClose}
      describe={(v) => [v.title, units.find((u) => u.id === v.departmentId)?.name, grades.find((g) => g.id === v.gradeId)?.code, t('seatsAre', { n: n(v.approvedHeadcount) }), !v.isActive && t('Closed')].filter(Boolean).join(' · ')}
      read={(form) => ({
        title: String(form.get('title')), titleBn: String(form.get('titleBn')), departmentId: String(form.get('departmentId')), gradeId: String(form.get('gradeId')),
        approvedHeadcount: Number(form.get('approvedHeadcount')), jobFamilyId: orNull(form.get('jobFamilyId')) as string | null, reportsToId: orNull(form.get('reportsToId')) as string | null,
        more: { ...readMore('posMore', form, d?.more), locationId: orNull(form.get('locationId')), costCentreId: orNull(form.get('costCentreId')) },
      })}>
      <Field label={t('nameEn')}><input name="title" required maxLength={200} defaultValue={d?.title} /></Field>
      <Field label={t('nameBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={d?.titleBn ?? ''} /></Field>
      <Field label={t('department')}><Choose required name="departmentId" value={d?.departmentId} options={units.filter((u) => u.isActive)} /></Field>
      <Field label={t('grade')}><Choose required name="gradeId" value={d?.gradeId} options={grades.map((g) => ({ id: g.id, name: `${g.code} · ${g.name}` }))} /></Field>
      <Field label={t('seats')}><input name="approvedHeadcount" type="number" required min={1} max={100000} defaultValue={d?.approvedHeadcount ?? 1} /></Field>
      <Field label={t('reportsTo')}><Choose name="reportsToId" value={d?.reportsToId} options={jobs.filter((p) => p.isActive && p.id !== detail?.id).map((p) => ({ id: p.id, name: `${p.title} · ${p.department}` }))} /></Field>
      <Field label={t('JobFamily')}><Choose name="jobFamilyId" value={d?.jobFamilyId} options={lists.filter((l) => l.kind === 'JobFamily' && (l.isActive || l.id === d?.jobFamilyId))} /></Field>
      {([['locationId', 'Location'], ['costCentreId', 'CostCentre']] as const).map(([key, kind]) => <Field key={key} label={t(kind)}><Choose name={key} value={d?.more?.[key] as string | null} options={lists.filter((l) => l.kind === kind && (l.isActive || l.id === d?.more?.[key]))} /></Field>)}
      <MoreInputs form="posMore" start={d?.more ?? { kind: 'Regular' }} />
    </OrgDialog>
  );
}

/** Grades, reasons and the simple lists: a code, two names and little more. */
function EntryDialog({ kind, id, data, onClose }: { kind: 'grade' | 'list' | 'reason'; id?: string; data: Data; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const reasons = useApi<Reason[]>('/event-reasons', kind === 'reason');
  const grade = kind === 'grade' ? data.grades.find((g) => g.id === id) : undefined;
  const entry = kind === 'list' ? data.lists.find((l) => l.id === id) : undefined;
  const reason = kind === 'reason' ? reasons.data?.find((r) => r.id === id) : undefined;
  const [newKind, setNewKind] = useState<ListKind>(listKinds[0]);
  const moreForm = (entry?.kind ?? newKind) === 'Location' ? 'placeMore' : 'listMore';
  const old = grade ?? entry ?? reason;
  const [removing, setRemoving] = useState(false);
  const path = { grade: '/organization/grades', list: '/organization/lists', reason: '/event-reasons' }[kind];
  const send = useSend((body: object) => (id ? api.put(`${path}/${id}`, body) : api.post(path, body)), () => { message(t('saved')); onClose(); });
  const submit = (form: FormData) => send.mutate({
    code: old?.code ?? form.get('code'), name: form.get('name'), nameBn: form.get('nameBn'),
    ...(kind === 'grade' && { rank: Number(form.get('rank')) }),
    ...(kind === 'list' && { kind: entry?.kind ?? form.get('kind'), isActive: !form.has('isClosed'), more: readMore(moreForm, form, entry?.more) }),
    ...(kind === 'reason' && { event: reason?.event ?? form.get('event') }),
  });
  if (removing && old) return <RemoveDialog path={`${path}/${id}`} name={`${old.code} · ${old.name}`} canClose={!!entry?.isActive} onBack={() => setRemoving(false)} onClose={onClose} />;
  return (
    <FormDialog title={old ? `${old.code} · ${old.name}` : t({ grade: 'addGrade', list: 'addEntry', reason: 'addReason' }[kind] as 'addGrade')} submit={t('save')}
      onSubmit={submit} onClose={onClose} error={send.error} busy={send.isPending}>
      {!old && <Field label={t('code')}><input name="code" required maxLength={200} /></Field>}
      {!old && kind === 'list' && <Field label={t('kind')}><select name="kind" value={newKind} onChange={(e) => setNewKind(e.target.value as ListKind)}>{listKinds.map((k) => <option key={k} value={k}>{t(k)}</option>)}</select></Field>}
      {!old && kind === 'reason' && <Field label={t('event')}><select name="event">{events.map((e) => <option key={e} value={e}>{t(e)}</option>)}</select></Field>}
      <Field label={t('nameEn')}><input name="name" required maxLength={200} defaultValue={old?.nameEn} /></Field>
      <Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={200} defaultValue={old?.nameBn ?? ''} /></Field>
      {kind === 'grade' && <Field label={t('rank')}><input name="rank" type="number" required min={1} max={1000} defaultValue={grade?.rank} /></Field>}
      {kind === 'list' && <MoreInputs key={moreForm} form={moreForm} start={entry?.more} />}
      {entry && <label className="check"><input type="checkbox" name="isClosed" defaultChecked={!entry.isActive} /> {t('Closed')}</label>}
      {old && <div className="wide"><button type="button" className="danger" onClick={() => setRemoving(true)}>{t('remove')}</button></div>}
    </FormDialog>
  );
}

const files = ['Locations', 'CostCentres', 'JobFamilies', 'Grades', 'Units', 'Positions'] as const;
type ImportResult = { rows: number; isSaved: boolean; problems: { row: number; column: string | null; code: string; message: string }[] };

/** For a new customer: one file for each list. Later files name what earlier ones have brought. */
function ImportDialog({ onClose }: { onClose: () => void }) {
  const { t, label } = useI18n();
  const message = useMessage();
  const [list, setList] = useState<(typeof files)[number]>('Locations');
  const [file, setFile] = useState<File>();
  const [checked, setChecked] = useState<ImportResult>();
  const send = useSend((save: boolean) => { const form = new FormData(); form.append('file', file!); return api.post<ImportResult>(`/organization/import/${list}?save=${save}`, form); },
    (r) => { if (r.isSaved) { message(t('saved')); onClose(); } else setChecked(r); });
  const ready = checked && checked.problems.length === 0 && checked.rows > 0;
  return (
    <FormDialog title={t('importExcel')} submit={ready ? t('asset.addN', { n: checked.rows }) : t('checkFile')} onClose={onClose} error={send.error} busy={send.isPending || !file} onSubmit={() => send.mutate(!!ready)}>
      <p className="wide">{t('org.importNote')}</p>
      <Field label={t('org.importWhat')}><select value={list} onChange={(e) => { setList(e.target.value as typeof list); setChecked(undefined); }}>{files.map((f, i) => <option key={f} value={f}>{i + 1}. {t(`org.import.${f}`)}</option>)}</select></Field>
      <p><button type="button" className="link" onClick={() => download(`/organization/import/${list}/template`, `${list}.xlsx`)}>{t('getTemplate')}</button></p>
      <div className="wide"><Field label={t('excelFile')}><input type="file" accept=".xlsx" required onChange={(e) => { setFile(e.target.files?.[0]); setChecked(undefined); }} /></Field></div>
      {checked && (checked.problems.length > 0 ? <ul className="wide requests">{checked.problems.slice(0, 100).map((p, i) => <li key={i}><b>{t('row', { n: p.row })}</b><span>{p.column && `${p.column}: `}{label(`error.${p.code}`, p.message)}</span></li>)}</ul>
        : <p className="wide notice">{checked.rows === 0 ? t('asset.fileIsEmpty') : t('fileIsClean', { n: checked.rows })}</p>)}
    </FormDialog>
  );
}

type Usage = { where: string; count: number; names: string[] };

/** Says first where an entry is used. Only one that nothing points at can go. */
function RemoveDialog({ path, name, canClose, onBack, onClose }: { path: string; name: string; canClose: boolean; onBack: () => void; onClose: () => void }) {
  const { t, label } = useI18n();
  const message = useMessage();
  const uses = useQuery({ queryKey: ['uses', path], queryFn: () => api.get<Usage[]>(`${path}/uses`), gcTime: 0, staleTime: 0 });
  const remove = useMutation({ mutationFn: () => api.remove(path), onError: () => uses.refetch() });
  const client = useQueryClient();
  const go = () => remove.mutate(undefined, { onSuccess: () => { message(t('removed')); onClose(); void client.invalidateQueries({ predicate: (q) => q.queryKey[0] !== 'uses' }); } });
  const free = uses.data?.length === 0;
  return (
    <FormDialog title={t('removing.title', { name })} submit={free ? t('remove') : undefined} onSubmit={go} onClose={onBack} error={remove.error ?? uses.error} busy={remove.isPending || uses.isFetching}>
      {!uses.data ? !uses.error && <p className="wide">{t('removing.checking')}</p>
        : free ? <p className="wide">{t('removing.free')}</p>
        : <>
          <p className="wide notice">{t('removing.inUse')}</p>
          <ul className="wide requests">{uses.data.map((u) => (
            <li key={u.where}><b>{label(`usedIn.${u.where}`, t('usedIn.other'))}</b><span>{u.names.slice(0, 5).join(', ')}{u.names.length > 0 && u.count > Math.min(5, u.names.length) && ' … '}{u.names.length === 0 || u.count > 5 ? t('removing.times', { n: u.count }) : ''}</span></li>
          ))}</ul>
          <p className="wide hint">{t(canClose ? 'removing.closeInstead' : 'removing.changeFirst')}</p>
        </>}
    </FormDialog>
  );
}
