import { useState, type ReactNode } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type AttachedFile, type ComplianceOverview, type DisciplineCase, type DisciplineList, type DisciplineOutcome, type DisciplineState, type DutyArea, type DutyCalendar, type DutyRow, type DutyTask, type Frequency, type IncidentDetail, type IncidentKind, type IncidentList, type IncidentSeverity, type IncidentState, type Me, type MyCompliance, type PolicyState, type ReadyDuty } from '../api';
import { useI18n } from '../i18n';
import { MoreFolded, readMore, useMoreFacts } from '../more';
import { Contractors } from './Contractors';
import { Attach, Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Status, Tabs, addDays, today, useDelayed, useMessage, useSave, useSend, type Choice } from '../ui';

const kinds: IncidentKind[] = ['Accident', 'NearMiss', 'Fire', 'Security', 'Data', 'Other'];
const severities: IncidentSeverity[] = ['Low', 'Medium', 'High', 'Critical'];
const incidentTones: Record<IncidentState, string> = { Reported: 'bad', Investigating: 'wait', Closed: 'good' };
const areas: DutyArea[] = ['Labour', 'Tax', 'Safety', 'Licence', 'Data', 'Other'];
const frequencies: Frequency[] = ['Once', 'Monthly', 'EveryTwoMonths', 'Quarterly', 'HalfYearly', 'Yearly'];
const caseTones: Record<DisciplineState, string> = { Raised: 'bad', Dropped: '', Noticed: 'wait', Answered: 'bad', Proposed: 'info', Decided: 'info', Appealed: 'bad', Final: 'good' };
const outcomes: DisciplineOutcome[] = ['NoAction', 'VerbalWarning', 'WrittenWarning', 'FinalWarning', 'Suspension', 'Dismissal'];

function Severity({ value }: { value: IncidentSeverity }) {
  const { t } = useI18n();
  return <span className={`status ${value === 'High' || value === 'Critical' ? 'bad' : value === 'Medium' ? 'wait' : ''}`}>{t(`comp.severity.${value}`)}</span>;
}

export function CaseState({ value }: { value: DisciplineState }) {
  const { t } = useI18n();
  return <span className={`status ${caseTones[value]}`}>{t(`comp.case.${value}`)}</span>;
}

function DutyDue({ due, state, isLate }: { due: string; state: DutyTask['state']; isLate: boolean }) {
  const { t, date } = useI18n();
  return state !== 'Open' ? <span className="status good">{t(`comp.duty.${state}`)}</span> : <span className={`status ${isLate ? 'bad' : due <= addDays(today(), 14) ? 'wait' : ''}`}>{t(isLate ? 'comp.lateSince' : 'comp.dueOn', { date: date(due) })}</span>;
}

type Tab = 'mine' | 'incidents' | 'calendar' | 'duties' | 'contractors' | 'allIncidents' | 'policies' | 'cases' | 'overview';

export function Compliance({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const [raising, setRaising] = useState(false);
  const mine = useApi<MyCompliance>('/compliance');
  return (
    <Page title={t('comp.title')} note={t('comp.note')} actions={mine.data?.canRaise && <button onClick={() => setRaising(true)}>{t('comp.raise')}</button>}>
      <Loaded query={mine}>{(m) => {
        const tabs: Tab[] = [...(me.employmentId ? ['mine', 'incidents'] as Tab[] : []), ...(m.isOfficer ? ['calendar', 'duties', 'contractors', 'allIncidents', 'policies'] as Tab[] : []), ...(m.isHandler ? ['cases'] as Tab[] : []), ...(m.isOfficer || m.isManagement ? ['overview'] as Tab[] : [])];
        const tab = tabs.find((x) => x === params.get('tab')) ?? tabs[0];
        return (
          <>
            <Tabs names={tabs.map((x) => [x, t(`comp.tab.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
            {tab === 'mine' && <Mine mine={m} />}
            {tab === 'incidents' && <MyIncidents list={m.incidents} />}
            {tab === 'calendar' && <Calendar />}
            {tab === 'duties' && <Duties />}
            {tab === 'contractors' && <Contractors />}
            {tab === 'allIncidents' && <Incidents />}
            {tab === 'policies' && <PolicyStates />}
            {tab === 'cases' && <CaseList onRaise={() => setRaising(true)} />}
            {tab === 'overview' && <Overview />}
            {tabs.length === 0 && <Card><p className="empty">{t('comp.nothingForYou')}</p></Card>}
          </>
        );
      }}</Loaded>
      {raising && <RaiseDialog onClose={() => setRaising(false)} />}
    </Page>
  );
}

function Mine({ mine }: { mine: MyCompliance }) {
  const { t, date } = useI18n();
  return (
    <>
      <Card title={t('comp.myDuties')}>
        {mine.tasks.length === 0 ? <p className="empty">{t('comp.noDuties')}</p> : <ul className="requests">{mine.tasks.map((x) => <li key={x.id}><Link to={`/compliance/tasks/${x.id}`}>{x.title}</Link><DutyDue due={x.due} state="Open" isLate={x.isLate} /></li>)}</ul>}
      </Card>
      {mine.cases.length > 0 && (
        <Card title={t('comp.casesAboutMe')}>
          <ul className="requests">{mine.cases.map((c) => <li key={c.id}><Link to={`/compliance/cases/${c.id}`}>{c.number}</Link><span>{date(c.noticedOn)}{c.answerBy && c.state === 'Noticed' && ` · ${t('comp.answerBy', { date: date(c.answerBy) })}`}</span><CaseState value={c.state} /></li>)}</ul>
        </Card>
      )}
    </>
  );
}

function MyIncidents({ list }: { list: MyCompliance['incidents'] }) {
  const { t, time } = useI18n();
  const [params, setParams] = useSearchParams();
  const [open, setOpen] = useState(params.has('new'));
  return (
    <Card title={t('comp.tab.incidents')} actions={<button className="primary" onClick={() => setOpen(true)}>{t('comp.report')}</button>}>
      <p className="hint">{t('comp.reportNote')}</p>
      {list.length === 0 ? <p className="empty">{t('comp.noIncidents')}</p> : <ul className="requests">{list.map((i) => <li key={i.id}><Link to={`/compliance/incidents/${i.id}`}>{i.number}</Link><span>{t(`comp.kind.${i.kind}`)} · {i.place} · {time(i.at)}</span>{i.toDo > 0 && <span className="status bad">{t('comp.forYouN', { n: i.toDo })}</span>}<span className={`status ${incidentTones[i.state]}`}>{t(`comp.incident.${i.state}`)}</span></li>)}</ul>}
      {open && <ReportDialog start={params} onClose={() => { setOpen(false); setParams({ tab: 'incidents' }, { replace: true }); }} />}
    </Card>
  );
}

function ReportDialog({ start, onClose }: { start: URLSearchParams; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((form: FormData) => api.post<{ number: string }>('/compliance/incidents', { kind: form.get('kind'), at: form.get('at'), place: form.get('place'), text: form.get('text'), hurt: Number(form.get('hurt') || 0), more: readMore('incMore', form) }), (r) => { message(t('comp.reported', { number: r.number })); onClose(); });
  return (
    <FormDialog title={t('comp.report')} submit={t('send')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
      <p className="wide notice">{t('comp.dangerFirst')}</p>
      <Field label={t('comp.what')}><select name="kind" defaultValue={kinds.find((k) => k === start.get('kind')) ?? 'Accident'}>{kinds.map((k) => <option key={k} value={k}>{t(`comp.kind.${k}`)}</option>)}</select></Field>
      <Field label={t('comp.when')}><input name="at" type="datetime-local" required max={`${today()}T23:59`} /></Field>
      <Field label={t('comp.where')}><input name="place" required maxLength={200} defaultValue={start.get('place') ?? ''} /></Field>
      <Field label={t('comp.hurt')}><input name="hurt" type="number" min={0} max={1000} defaultValue={0} /></Field>
      <div className="wide"><Field label={t('comp.tellIt')}><textarea name="text" required maxLength={8000} defaultValue={start.get('text') ?? ''} /></Field></div>
      <MoreFolded form="incMore" without={['mustTellAuthority', 'toldAuthorityOn', 'authorityNo']} />
    </FormDialog>
  );
}

function Calendar() {
  const { t, date } = useI18n();
  const [range, setRange] = useState(() => ({ from: `${today().slice(0, 7)}-01`, to: addDays(today(), 92) }));
  const [area, setArea] = useState('');
  const list = useApi<DutyCalendar>(`/compliance/calendar?from=${range.from}&to=${range.to}`, !!range.from && !!range.to);
  return (
    <Card title={t('comp.tab.calendar')} actions={<button onClick={() => download(`/compliance/calendar.xlsx?from=${range.from}&to=${range.to}`, 'compliance.xlsx')}>{t('excel')}</button>}>
      <div className="filters">
        <Field label={t('from')}><input type="date" value={range.from} onChange={(e) => setRange({ ...range, from: e.target.value })} /></Field>
        <Field label={t('to')}><input type="date" value={range.to} min={range.from} onChange={(e) => setRange({ ...range, to: e.target.value })} /></Field>
        <Field label={t('comp.area')}><select value={area} onChange={(e) => setArea(e.target.value)}><option value="">{t('all')}</option>{areas.map((a) => <option key={a} value={a}>{t(`comp.area.${a}`)}</option>)}</select></Field>
      </div>
      <Loaded query={list}>{(l) => {
        const shown = l.items.filter((x) => !area || x.area === area);
        return (
          <>
            {l.late > 0 && <p className="notice">{t('comp.lateN', { n: l.late })}</p>}
            {shown.length === 0 ? <p className="empty">{t('comp.calendarEmpty')}</p> : (
              <div className="scroll"><table><thead><tr><th>{t('comp.due')}</th><th>{t('comp.duty')}</th><th>{t('comp.owner')}</th><th>{t('state')}</th></tr></thead>
                <tbody>{shown.map((x) => <tr key={x.id}><td className="nowrap">{date(x.due)}</td><td><Link to={`/compliance/tasks/${x.id}`}>{x.title}</Link><br /><small>{[t(`comp.area.${x.area}`), x.source, x.files > 0 && t('comp.filesN', { n: x.files })].filter(Boolean).join(' · ')}</small></td><td>{x.owner ?? '–'}</td><td><DutyDue {...x} />{x.doneOn && <><br /><small>{date(x.doneOn)}, {x.doneBy}</small></>}</td></tr>)}</tbody></table></div>
            )}
          </>
        );
      }}</Loaded>
    </Card>
  );
}

function Duties() {
  const { t, date } = useI18n();
  const [editing, setEditing] = useState<DutyRow | 'new' | 'ready'>();
  const list = useApi<DutyRow[]>('/compliance/duties');
  return (
    <Card title={t('comp.tab.duties')} actions={<><button onClick={() => setEditing('ready')}>{t('comp.readyList')}</button><button className="primary" onClick={() => setEditing('new')}>{t('comp.newDuty')}</button></>}>
      <p className="hint">{t('comp.dutiesNote')}</p>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('comp.noDutiesYet')}</p> : (
        <div className="scroll"><table><thead><tr><th>{t('comp.duty')}</th><th>{t('comp.frequency')}</th><th>{t('comp.firstDue')}</th><th>{t('comp.owner')}</th></tr></thead>
          <tbody>{all.map((x) => <tr key={x.id}><td><button className="link" onClick={() => setEditing(x)}>{x.data.title}</button> {x.data.isRetired && <span className="status">{t('notUsed')}</span>}<br /><small>{[t(`comp.area.${x.data.area}`), x.data.source].filter(Boolean).join(' · ')}</small></td><td>{t(`comp.every.${x.data.frequency}`)}</td><td>{date(x.data.firstDue)}</td><td>{x.owner ?? <span className="status bad">{t('comp.nobody')}</span>}</td></tr>)}</tbody></table></div>
      )}</Loaded>
      {editing === 'ready' && <ReadyDialog onClose={() => setEditing(undefined)} />}
      {editing && editing !== 'ready' && <DutyDialog duty={editing === 'new' ? undefined : editing} onClose={() => setEditing(undefined)} />}
    </Card>
  );
}

/** Duties that most companies in Bangladesh have. They are only a start. */
function ReadyDialog({ onClose }: { onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const list = useApi<ReadyDuty[]>('/compliance/duties/ready');
  const [days, setDays] = useState<Record<string, string>>({});
  const [chosen, setChosen] = useState<string[]>([]);
  const [owner, setOwner] = useState<Choice | null>(null);
  const take = useSend(() => api.post<{ added: number }>('/compliance/duties/ready', list.data!.filter((d) => chosen.includes(d.key)).map((d) => ({ key: d.key, firstDue: days[d.key] ?? d.firstDue, ownerId: owner!.id }))),
    (r) => { message(t('comp.readyAdded', { n: r.added })); onClose(); });
  return (
    <FormDialog title={t('comp.readyList')} submit={t('asset.addN', { n: chosen.length })} onClose={onClose} error={take.error} busy={take.isPending || !owner || chosen.length === 0} onSubmit={() => take.mutate(undefined)}>
      <p className="wide notice">{t('comp.readyNote')}</p>
      <PersonPicker label={t('comp.owner')} own value={owner} onChange={setOwner} />
      <div className="wide"><Loaded query={list}>{(all) => (
        <ul className="ready">{all.map((d) => (
          <li key={d.key}>
            <label className="check"><input type="checkbox" disabled={d.isThere} checked={d.isThere || chosen.includes(d.key)} onChange={(e) => setChosen(e.target.checked ? [...chosen, d.key] : chosen.filter((x) => x !== d.key))} /><b>{d.title}</b></label>
            <small>{t(`comp.area.${d.area}`)} · {t(`comp.every.${d.frequency}`)} · {d.source}</small><small>{d.about}</small>
            {d.isThere ? <span className="status good">{t('comp.isThere')}</span> : chosen.includes(d.key) && <Field label={t('comp.firstDue')}><input type="date" required value={days[d.key] ?? d.firstDue} onChange={(e) => setDays({ ...days, [d.key]: e.target.value })} /></Field>}
          </li>
        ))}</ul>
      )}</Loaded></div>
    </FormDialog>
  );
}

function DutyDialog({ duty, onClose }: { duty?: DutyRow; onClose: () => void }) {
  const { t } = useI18n();
  const d = duty?.data;
  const [owner, setOwner] = useState<Choice | null>(duty?.owner ? { id: d!.ownerId, name: duty.owner } : null);
  const save = useSave((form) => {
    const body = { title: form.get('title'), titleBn: form.get('titleBn') || null, about: form.get('about') || null, area: form.get('area'), source: form.get('source') || null, frequency: form.get('frequency'), firstDue: form.get('firstDue'), ownerId: owner!.id, warnDays: Number(form.get('warnDays')), needsProof: form.has('needsProof'), isRetired: form.has('isRetired') };
    return duty ? api.put(`/compliance/duties/${duty.id}`, body) : api.post('/compliance/duties', body);
  }, onClose);
  return (
    <FormDialog title={t(duty ? 'comp.duty' : 'comp.newDuty')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || !owner} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('help.titleEn')}><input name="title" required maxLength={200} defaultValue={d?.title} /></Field>
      <Field label={t('help.titleBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={d?.titleBn ?? ''} /></Field>
      <Field label={t('comp.area')}><select name="area" defaultValue={d?.area}>{areas.map((a) => <option key={a} value={a}>{t(`comp.area.${a}`)}</option>)}</select></Field>
      <Field label={t('comp.source')}><input name="source" maxLength={300} defaultValue={d?.source ?? ''} placeholder={t('comp.sourceExample')} /></Field>
      <Field label={t('comp.frequency')}><select name="frequency" defaultValue={d?.frequency ?? 'Monthly'}>{frequencies.map((f) => <option key={f} value={f}>{t(`comp.every.${f}`)}</option>)}</select></Field>
      <Field label={t('comp.firstDue')}><input name="firstDue" type="date" required defaultValue={d?.firstDue} /></Field>
      <PersonPicker label={t('comp.owner')} own value={owner} onChange={setOwner} />
      <Field label={t('comp.warnDays')}><input name="warnDays" type="number" required min={0} max={90} defaultValue={d?.warnDays ?? 7} /></Field>
      <div className="wide"><Field label={t('comp.whatToDo')}><textarea name="about" maxLength={2000} defaultValue={d?.about ?? ''} /></Field></div>
      <div className="wide"><Check name="needsProof" on={d?.needsProof}>{t('comp.needsProof')}</Check>{duty && <Check name="isRetired" on={d!.isRetired}>{t('notUsed')}</Check>}</div>
    </FormDialog>
  );
}

function Files({ path, list, canRemove = false, extra }: { path: string; list: AttachedFile[]; canRemove?: boolean; extra?: ReactNode }) {
  const { t } = useI18n();
  const drop = useSend((id: string) => api.remove(`${path}/${id}`));
  return (
    <>
      <ErrorNote error={drop.error} />
      {list.length === 0 ? <p className="empty">{t('comp.noFiles')}</p> : <ul className="requests">{list.map((f) => <li key={f.id}><button className="link" onClick={() => download(`${path}/${f.id}`, f.name)}>{f.name}</button><span>{f.addedBy}</span>{extra && !f.isShared && <span className="status">{t('comp.notShared')}</span>}{canRemove && <button className="link" disabled={drop.isPending} onClick={() => drop.mutate(f.id)}>{t('remove')}</button>}</li>)}</ul>}
      {extra}
    </>
  );
}

const useUpload = (path: string) => useSend(({ file, isShared }: { file: File; isShared?: boolean }) => { const form = new FormData(); form.append('file', file); if (isShared !== undefined) form.append('isShared', String(isShared)); return api.post(path, form); });

export function DutyTaskPage() {
  const { id } = useParams();
  const { t, date } = useI18n();
  const path = `/compliance/tasks/${id}`;
  const task = useApi<DutyTask>(path);
  const upload = useUpload(`${path}/files`);
  const save = useSave((form) => api.put(path, { state: form.get('state') ?? 'Done', on: form.get('on') || null, note: form.get('note') || null }));
  const reopen = useSend(() => api.put(path, { state: 'Open', on: null, note: null }));
  return (
    <Loaded query={task}>{(x) => (
      <Page title={x.title} note={<>{t(`comp.area.${x.area}`)}{x.state !== 'Open' && ` · ${t('comp.dueOn', { date: date(x.due) })}`} <DutyDue {...x} /></>} actions={<><Link to="/compliance">{t('comp.back')}</Link>{x.isOfficer && x.state !== 'Open' && <button disabled={reopen.isPending} onClick={() => reopen.mutate(undefined)}>{t('comp.openAgain')}</button>}</>}>
        <Card>
          {x.about && <p className="long">{x.about}</p>}
          <Facts items={[[t('comp.source'), x.source], [t('comp.owner'), x.owner], [t('comp.doneOn'), x.doneOn && `${date(x.doneOn)}, ${x.doneBy}`], [t('note'), x.note]]} />
          <ErrorNote error={reopen.error} />
        </Card>
        <Card title={t('comp.proof')} actions={<Attach text={t('eng.attach')} busy={upload.isPending} onFile={(file) => upload.mutate({ file })} />}>
          <ErrorNote error={upload.error} />
          {x.needsProof && x.files.length === 0 && x.state === 'Open' && <p className="notice">{t('comp.proofFirst')}</p>}
          <Files path={`${path}/files`} list={x.files} canRemove={x.state === 'Open'} />
        </Card>
        {x.state === 'Open' && (
          <Card title={t('comp.markDone')}>
            <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
              <div className="form">
                {x.isOfficer && <Field label={t('result')}><select name="state">{(['Done', 'NotNeeded'] as const).map((s) => <option key={s} value={s}>{t(`comp.duty.${s}`)}</option>)}</select></Field>}
                <Field label={t('comp.doneOn')}><input name="on" type="date" max={today()} defaultValue={today()} /></Field>
                <div className="wide"><Field label={t('note')}><input name="note" maxLength={1000} placeholder={t('comp.noteExample')} /></Field></div>
              </div>
              <ErrorNote error={save.error} />
              <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>
            </form>
          </Card>
        )}
      </Page>
    )}</Loaded>
  );
}

function Incidents() {
  const { t, time, n } = useI18n();
  const [filter, setFilter] = useState({ kind: '', state: '' });
  const [page, setPage] = useState(1);
  const query = new URLSearchParams(Object.entries(filter).filter(([, v]) => v));
  const list = useApi<IncidentList>(`/compliance/incidents?${query}&page=${page}`);
  const set = (part: Partial<typeof filter>) => { setFilter({ ...filter, ...part }); setPage(1); };
  return (
    <Card title={t('comp.tab.allIncidents')} actions={<button onClick={() => download(`/compliance/incidents.xlsx?${query}`, 'incidents.xlsx')}>{t('excel')}</button>}>
      <div className="filters">
        <Field label={t('kind')}><select value={filter.kind} onChange={(e) => set({ kind: e.target.value })}><option value="">{t('all')}</option>{kinds.map((k) => <option key={k} value={k}>{t(`comp.kind.${k}`)}</option>)}</select></Field>
        <Field label={t('state')}><select value={filter.state} onChange={(e) => set({ state: e.target.value })}><option value="">{t('all')}</option>{(Object.keys(incidentTones) as IncidentState[]).map((s) => <option key={s} value={s}>{t(`comp.incident.${s}`)}</option>)}</select></Field>
      </div>
      <Loaded query={list}>{(l) => l.items.length === 0 ? <p className="empty">{t('comp.noIncidentsHere')}</p> : (
        <>
          <div className="scroll"><table><thead><tr><th>{t('number')}</th><th>{t('comp.what')}</th><th>{t('comp.severity')}</th><th className="num">{t('comp.hurt')}</th><th>{t('comp.actions')}</th><th>{t('state')}</th></tr></thead>
            <tbody>{l.items.map((i) => <tr key={i.id}><td className="nowrap"><Link to={`/compliance/incidents/${i.id}`}>{i.number}</Link></td><td><b>{t(`comp.kind.${i.kind}`)}</b> · {i.place}<br /><small>{time(i.at)} · {i.reportedBy}</small></td><td><Severity value={i.severity} /></td><td className="num">{n(i.hurt)}</td><td>{i.actionsOpen > 0 ? <>{t('comp.openN', { n: i.actionsOpen })} {i.actionsLate > 0 && <span className="status bad">{t('comp.lateShort', { n: i.actionsLate })}</span>}</> : '–'}</td><td><span className={`status ${incidentTones[i.state]}`}>{t(`comp.incident.${i.state}`)}</span></td></tr>)}</tbody></table></div>
          <Pager total={l.total} size={l.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
    </Card>
  );
}

export function IncidentPage() {
  const { id } = useParams();
  const { t, date, time, n } = useI18n();
  const [working, setWorking] = useState(false);
  const path = `/compliance/incidents/${id}`;
  const more = useMoreFacts();
  const incident = useApi<IncidentDetail>(path);
  const upload = useUpload(`${path}/files`);
  const done = useSend(({ action, isDone }: { action: string; isDone: boolean }) => api.put(`${path}/actions/${action}`, { isDone }));
  return (
    <Loaded query={incident}>{(i) => (
      <Page title={`${i.number}: ${t(`comp.kind.${i.kind}`)}`} note={<>{i.place} · {time(i.at)} <span className={`status ${incidentTones[i.state]}`}>{t(`comp.incident.${i.state}`)}</span></>} actions={<><Link to={`/compliance?tab=${i.isOfficer ? 'allIncidents' : 'incidents'}`}>{t('comp.back')}</Link>{i.isOfficer && <button className="primary" onClick={() => setWorking(true)}>{t('comp.work')}</button>}</>}>
        <Card>
          <p className="long">{i.text}</p>
          <Facts items={[[t('comp.reportedBy'), i.reportedBy], [t('comp.severity'), <Severity value={i.severity} />], [t('comp.hurt'), n(i.hurt)], [t('comp.lostDays'), n(i.lostDays)], [t('comp.closed'), i.closedOn && `${date(i.closedOn)}, ${i.closedBy}`], ...more('incMore', i.more)]} />
          {i.cause && <><h3 className="gap-above">{t('comp.cause')}</h3><p className="long">{i.cause}</p></>}
          {i.result && <><h3 className="gap-above">{t('result')}</h3><p className="long">{i.result}</p></>}
        </Card>
        <Card title={t('comp.actions')}>
          <ErrorNote error={done.error} />
          {i.actions.length === 0 ? <p className="empty">{t('comp.noActions')}</p> : <ul className="requests">{i.actions.map((a) => (
            <li key={a.id}><b>{a.text}</b><span>{a.owner ?? '–'} · {t('comp.dueOn', { date: date(a.due) })}</span>{a.doneOn ? <span className="status good">{t('comp.doneAt', { date: date(a.doneOn) })}</span> : a.isLate && <span className="status bad">{t('comp.isLate')}</span>}
              {(a.isMine || i.isOfficer) && i.state !== 'Closed' && <button disabled={done.isPending} onClick={() => done.mutate({ action: a.id, isDone: !a.doneOn })}>{t(a.doneOn ? 'comp.notDone' : 'comp.isDone')}</button>}</li>
          ))}</ul>}
        </Card>
        <Card title={t('comp.files')} actions={<Attach text={t('eng.attach')} busy={upload.isPending} onFile={(file) => upload.mutate({ file })} />}><ErrorNote error={upload.error} /><Files path={`${path}/files`} list={i.files} /></Card>
        {working && <WorkDialog incident={i} path={path} onClose={() => setWorking(false)} />}
      </Page>
    )}</Loaded>
  );
}

type Step = { key: string; id: string | null; text: string; owner: Choice | null; due: string };

function WorkDialog({ incident: i, path, onClose }: { incident: IncidentDetail; path: string; onClose: () => void }) {
  const { t } = useI18n();
  const [steps, setSteps] = useState<Step[]>(i.actions.map((a) => ({ key: a.id, id: a.id, text: a.text, owner: { id: a.ownerId, name: a.owner ?? '–' }, due: a.due })));
  const change = (key: string, part: Partial<Step>) => setSteps(steps.map((s) => (s.key === key ? { ...s, ...part } : s)));
  const save = useSave((form) => api.put(path, {
    kind: form.get('kind'), state: form.get('state'), severity: form.get('severity'), hurt: Number(form.get('hurt') || 0), lostDays: Number(form.get('lostDays') || 0), cause: form.get('cause') || null, result: form.get('result') || null, more: readMore('incMore', form),
    actions: steps.map((s) => ({ id: s.id, text: s.text, ownerId: s.owner!.id, due: s.due })),
  }), onClose);
  return (
    <FormDialog title={`${t('comp.work')}: ${i.number}`} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || steps.some((s) => !s.owner)} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('kind')}><select name="kind" defaultValue={i.kind}>{kinds.map((k) => <option key={k} value={k}>{t(`comp.kind.${k}`)}</option>)}</select></Field>
      <Field label={t('state')}><select name="state" defaultValue={i.state === 'Reported' ? 'Investigating' : i.state}>{(Object.keys(incidentTones) as IncidentState[]).map((s) => <option key={s} value={s}>{t(`comp.incident.${s}`)}</option>)}</select></Field>
      <Field label={t('comp.severity')}><select name="severity" defaultValue={i.severity}>{severities.map((s) => <option key={s} value={s}>{t(`comp.severity.${s}`)}</option>)}</select></Field>
      <Field label={t('comp.hurt')}><input name="hurt" type="number" min={0} max={1000} defaultValue={i.hurt} /></Field>
      <Field label={t('comp.lostDays')}><input name="lostDays" type="number" min={0} max={10000} defaultValue={i.lostDays} /></Field>
      <div className="wide"><Field label={t('comp.causeAsk')}><textarea name="cause" maxLength={4000} defaultValue={i.cause ?? ''} /></Field></div>
      <div className="wide"><Field label={t('result')}><textarea name="result" maxLength={4000} defaultValue={i.result ?? ''} /></Field></div>
      <MoreFolded form="incMore" start={i.more} />
      <fieldset className="wide"><legend>{t('comp.actions')}</legend>
        {steps.map((s) => (
          <div className="form" key={s.key}>
            <div className="wide"><Field label={t('comp.whatToDo')}><input required maxLength={1000} value={s.text} onChange={(e) => change(s.key, { text: e.target.value })} /></Field></div>
            <PersonPicker label={t('comp.owner')} own value={s.owner} onChange={(owner) => change(s.key, { owner })} />
            <Field label={t('comp.due')}><input type="date" required value={s.due} onChange={(e) => change(s.key, { due: e.target.value })} /></Field>
            <div className="wide"><button type="button" className="link" onClick={() => setSteps(steps.filter((x) => x.key !== s.key))}>{t('remove')}</button></div>
          </div>
        ))}
        <button type="button" onClick={() => setSteps([...steps, { key: String(Date.now()), id: null, text: '', owner: null, due: addDays(today(), 7) }])}>{t('comp.addAction')}</button>
      </fieldset>
      <p className="wide hint">{t('comp.closeNote')}</p>
    </FormDialog>
  );
}

function PolicyStates() {
  const { t, date, n } = useI18n();
  const message = useMessage();
  const list = useApi<PolicyState[]>('/compliance/policies');
  const remind = useSend((id: string) => api.post<{ told: number }>(`/compliance/policies/${id}/remind`, {}), (r) => message(t('comp.remindedN', { n: r.told })));
  return (
    <>
      <p className="hint">{t('comp.policiesNote')}</p>
      <ErrorNote error={remind.error} />
      <Loaded query={list}>{(all) => all.length === 0 ? <Card><p className="empty">{t('comp.noPolicies')}</p></Card> : <>{all.map((p) => (
        <Card key={p.policyId} title={p.title} actions={p.missingCount > 0 && <button disabled={remind.isPending} onClick={() => remind.mutate(p.policyId)}>{t('comp.remind')}</button>}>
          <p>{t('comp.confirmedOf', { done: n(p.confirmed), all: n(p.needed) })} <span className={`status ${p.missingCount ? 'wait' : 'good'}`}>{p.needed ? t('percent', { n: n(Math.floor((100 * p.confirmed) / p.needed)) }) : '–'}</span> <small>{t('doc.versionSince', { n: p.version, date: date(p.since) })}</small></p>
          {p.missingCount > 0 && <details><summary>{t('comp.missingN', { n: p.missingCount })}</summary><ul className="requests">{p.missing.map((x) => <li key={x.id}><b>{x.fullName}</b><span>{x.employeeNo} · {x.department}</span></li>)}</ul>{p.missingCount > p.missing.length && <p className="hint">{t('comp.andMore', { n: p.missingCount - p.missing.length })}</p>}</details>}
        </Card>
      ))}</>}</Loaded>
    </>
  );
}

function RaiseDialog({ onClose }: { onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const [person, setPerson] = useState<Choice | null>(null);
  const send = useSend((form: FormData) => api.post<{ number: string }>('/compliance/cases', { employmentId: person!.id, text: form.get('text') }), (r) => { message(t('comp.raised', { number: r.number })); onClose(); });
  return (
    <FormDialog title={t('comp.raise')} submit={t('send')} onClose={onClose} error={send.error} busy={send.isPending || !person} onSubmit={(form) => send.mutate(form)}>
      <p className="wide hint">{t('comp.raiseNote')}</p>
      <PersonPicker label={t('employee')} value={person} onChange={setPerson} />
      <div className="wide"><Field label={t('comp.whatTheyDid')}><textarea name="text" required maxLength={8000} /></Field></div>
    </FormDialog>
  );
}

function CaseList({ onRaise }: { onRaise: () => void }) {
  const { t, date } = useI18n();
  const [search, setSearch] = useState('');
  const [isOpen, setIsOpen] = useState(true);
  const [setting, setSetting] = useState(false);
  const words = useDelayed(search).trim().toLocaleLowerCase();
  const list = useApi<DisciplineList>('/compliance/cases');
  const save = useSave((form) => api.put('/compliance/cases/settings', { answerDays: Number(form.get('answerDays')), appealDays: Number(form.get('appealDays')), warningMonths: Number(form.get('warningMonths')) }), () => setSetting(false));
  return (
    <Card title={t('comp.tab.cases')} actions={<>{list.data?.canSet && <button onClick={() => setSetting(true)}>{t('comp.days')}</button>}<button className="primary" onClick={onRaise}>{t('comp.raise')}</button></>}>
      <p className="hint">{t('comp.casesNote')}</p>
      <div className="filters"><Field label={t('comp.searchCase')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field><label className="check"><input type="checkbox" checked={isOpen} onChange={(e) => setIsOpen(e.target.checked)} />{t('comp.onlyOpen')}</label></div>
      <Loaded query={list}>{(l) => {
        const shown = l.items.filter((c) => (!isOpen || (c.state !== 'Final' && c.state !== 'Dropped')) && (!words || `${c.number} ${c.name}`.toLocaleLowerCase().includes(words)));
        return shown.length === 0 ? <p className="empty">{t('comp.noCases')}</p> : (
          <div className="scroll"><table><thead><tr><th>{t('number')}</th><th>{t('employee')}</th><th>{t('date')}</th><th>{t('state')}</th><th>{t('comp.outcome')}</th></tr></thead>
            <tbody>{shown.map((c) => <tr key={c.id}><td className="nowrap"><Link to={`/compliance/cases/${c.id}`}>{c.number}</Link></td><td>{c.name}</td><td>{date(c.on)}</td><td><CaseState value={c.state} /> {c.isLate && <span className="status bad">{t('comp.noAnswerCame')}</span>}</td><td>{c.outcome ? t(`comp.outcome.${c.outcome}`) : '–'}{c.countsUntil && <><br /><small>{t('comp.countsUntil', { date: date(c.countsUntil) })}</small></>}</td></tr>)}</tbody></table></div>
        );
      }}</Loaded>
      {setting && list.data && (
        <FormDialog title={t('comp.days')} submit={t('save')} onClose={() => { setSetting(false); save.reset(); }} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          {(['answerDays', 'appealDays', 'warningMonths'] as const).map((k) => <Field key={k} label={t(`comp.${k}`)}><input name={k} type="number" required min={1} max={120} defaultValue={list.data.settings[k]} /></Field>)}
          <p className="wide hint">{t('comp.daysNote')}</p>
        </FormDialog>
      )}
    </Card>
  );
}

type CaseStep = 'notice' | 'drop' | 'answer' | 'hearing' | 'propose' | 'appeal' | 'appeal-answer';

export function DisciplinePage() {
  const { id } = useParams();
  const { t, date, time } = useI18n();
  const [open, setOpen] = useState<CaseStep>();
  const [isShared, setIsShared] = useState(false);
  const path = `/compliance/cases/${id}`;
  const query = useApi<DisciplineCase>(path);
  const upload = useUpload(`${path}/files`);
  return (
    <Loaded query={query}>{(c) => {
      const handles = !c.isMine;
      const at = (...states: DisciplineState[]) => states.includes(c.state);
      const canChange = c.requestStatus === 'Returned';
      return (
        <Page title={c.isMine ? c.number : `${c.number}: ${c.name}`} note={<>{date(c.on)} <CaseState value={c.state} /></>} actions={<>
          <Link to={`/compliance?tab=${c.isMine ? 'mine' : 'cases'}`}>{t('comp.back')}</Link>
          {handles && at('Raised', 'Noticed', 'Answered') && <button onClick={() => setOpen('drop')}>{t('comp.step.drop')}</button>}
          {handles && at('Raised') && <button className="primary" onClick={() => setOpen('notice')}>{t('comp.step.notice')}</button>}
          {handles && at('Noticed', 'Answered') && <><button onClick={() => setOpen('hearing')}>{t('comp.step.hearing')}</button><button className="primary" onClick={() => setOpen('propose')}>{t('comp.step.propose')}</button></>}
          {handles && at('Proposed') && canChange && <button className="primary" onClick={() => setOpen('propose')}>{t('comp.step.propose')}</button>}
          {handles && at('Appealed') && c.canAnswerAppeal && <button className="primary" onClick={() => setOpen('appeal-answer')}>{t('comp.step.appeal-answer')}</button>}
          {c.isMine && at('Noticed') && <button className="primary" onClick={() => setOpen('answer')}>{t('comp.step.answer')}</button>}
          {c.canAppeal && <button onClick={() => setOpen('appeal')}>{t('comp.step.appeal')}</button>}
        </>}>
          {c.isMine && at('Noticed') && c.answerBy && <p className="notice">{t('comp.yourSide', { date: date(c.answerBy) })}</p>}
          {c.canAppeal && c.appealBy && <p className="notice">{t('comp.youMayAppeal', { date: date(c.appealBy) })}</p>}
          {handles && at('Appealed') && !c.canAnswerAppeal && <p className="notice">{t('comp.somebodyElse')}</p>}
          {c.requestId && at('Proposed') && c.requestStatus && <p className="notice">{t('comp.waitsForApproval')} <Status value={c.requestStatus} /> <Link to={`/approvals/${c.requestId}`}>{t('comp.toRequest')}</Link></p>}
          <Card title={t('comp.course')}>
            <ul className="requests feed">
              {c.text && <Said title={t('comp.raisedTitle')} by={c.raisedBy} on={c.on} text={c.text} />}
              {c.notice && <Said title={t('comp.noticeTitle')} on={c.noticedOn} text={c.notice} note={c.answerBy && t('comp.answerBy', { date: date(c.answerBy) })} />}
              {c.answer && <Said title={t('comp.answerTitle')} on={c.answeredOn} text={c.answer} />}
              {c.hearingAt && <Said title={t('comp.hearingTitle')} text={c.hearingNotes ?? ''} note={`${time(c.hearingAt)}, ${c.hearingPlace}`} />}
              {c.outcome && <Said title={`${t('comp.outcome')}: ${t(`comp.outcome.${c.outcome}`)}`} on={c.decidedOn} text={c.reason ?? ''} note={c.countsUntil && t('comp.countsUntil', { date: date(c.countsUntil) })} />}
              {!c.outcome && at('Dropped') && <Said title={t('comp.case.Dropped')} text={c.reason ?? ''} />}
              {c.appeal && <Said title={t('comp.appealTitle')} text={c.appeal} />}
              {c.appealAnswer && <Said title={t('comp.appealAnswerTitle')} by={c.appealDecidedBy} text={c.appealAnswer} />}
            </ul>
          </Card>
          {handles && <Card title={t('comp.earlier')}>{c.earlier.length === 0 ? <p className="empty">{t('comp.noEarlier')}</p> : <ul className="requests">{c.earlier.map((e) => <li key={e.id}><Link to={`/compliance/cases/${e.id}`}>{e.number}</Link><span>{date(e.decidedOn)} · {t('comp.countsUntil', { date: date(e.countsUntil) })}</span><span className="status">{t(`comp.outcome.${e.outcome}`)}</span></li>)}</ul>}</Card>}
          <Card title={t('comp.files')} actions={!at('Dropped', 'Final') && <Attach text={t('eng.attach')} busy={upload.isPending} onFile={(file) => upload.mutate({ file, isShared: c.isMine || isShared })} />}>
            <ErrorNote error={upload.error} />
            <Files path={`${path}/files`} list={c.files} extra={handles && !at('Dropped', 'Final') && <label className="check"><input type="checkbox" checked={isShared} onChange={(e) => setIsShared(e.target.checked)} />{t('comp.shareNext')}</label>} />
          </Card>
          {open && <StepDialog discipline={c} step={open} path={path} onClose={() => setOpen(undefined)} />}
        </Page>
      );
    }}</Loaded>
  );
}

function Said({ title, by, on, text, note }: { title: string; by?: string | null; on?: string | null; text: string; note?: ReactNode }) {
  const { date } = useI18n();
  return <li className="stack"><b>{title}</b><small>{[by, on && date(on)].filter(Boolean).join(', ')}</small>{note && <small>{note}</small>}{text && <p className="long">{text}</p>}</li>;
}

function StepDialog({ discipline: c, step, path, onClose }: { discipline: DisciplineCase; step: CaseStep; path: string; onClose: () => void }) {
  const { t } = useI18n();
  const milder = step === 'appeal-answer' ? outcomes.slice(0, outcomes.indexOf(c.outcome!) + 1) : outcomes;
  const save = useSave((form) => {
    const text = form.get('text');
    const body = { notice: { text, answerBy: form.get('answerBy') || null }, hearing: { at: form.get('at') || null, place: form.get('place') || null, notes: text || null }, propose: { outcome: form.get('outcome'), reason: text }, 'appeal-answer': { outcome: form.get('outcome'), text }, drop: { text }, answer: { text }, appeal: { text } }[step];
    return api.post(`${path}/${step}`, body);
  }, onClose);
  return (
    <FormDialog title={t(`comp.step.${step}`)} submit={t(`comp.do.${step}`)} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <p className="wide hint">{t(`comp.stepNote.${step}`)}</p>
      {step === 'notice' && <Field label={t('comp.answerUntil')}><input name="answerBy" type="date" min={addDays(today(), 1)} /></Field>}
      {step === 'hearing' && <><Field label={t('comp.when')}><input name="at" type="datetime-local" required defaultValue={c.hearingAt?.slice(0, 16) ?? ''} /></Field><Field label={t('comp.where')}><input name="place" required maxLength={200} defaultValue={c.hearingPlace ?? ''} /></Field></>}
      {(step === 'propose' || step === 'appeal-answer') && <Field label={t('comp.outcome')}><select name="outcome" required defaultValue={step === 'propose' ? c.outcome ?? '' : c.outcome!}><option value="" disabled>{t('choose')}</option>{milder.map((o) => <option key={o} value={o}>{t(`comp.outcome.${o}`)}</option>)}</select></Field>}
      <div className="wide"><Field label={t(`comp.text.${step}`)}><textarea name="text" className="big" required={step !== 'hearing'} maxLength={step === 'propose' || step === 'drop' || step === 'appeal-answer' ? 4000 : 8000} defaultValue={step === 'notice' ? c.text ?? '' : step === 'hearing' ? c.hearingNotes ?? '' : step === 'propose' ? c.reason ?? '' : ''} /></Field></div>
    </FormDialog>
  );
}

function Overview() {
  const { t, n, month } = useI18n();
  const data = useApi<ComplianceOverview>('/compliance/overview');
  const percent = (value: number | null) => (value === null ? '–' : t('percent', { n: n(value) }));
  return (
    <Loaded query={data}>{(o) => {
      const most = Math.max(1, ...o.byKind.map((k) => k.count));
      const mostMonth = Math.max(1, ...o.months.map((m) => m.count));
      return (
        <>
          <div className="kpis">
            <Card><span>{t('comp.lateDuties')}</span><strong>{n(o.late)}</strong><small>{t('comp.next30', { n: o.next30 })}</small></Card>
            <Card><span>{t('comp.inTime')}</span><strong>{percent(o.inTime)}</strong><small>{t('comp.last12')}</small></Card>
            <Card><span>{t('comp.policiesConfirmed')}</span><strong>{percent(o.policiesConfirmed)}</strong></Card>
            <Card><span>{t('comp.incidentsYear')}</span><strong>{n(o.incidents)}</strong><small>{t('comp.stillOpenN', { n: o.incidentsOpen })}</small></Card>
            <Card><span>{t('comp.daysSince')}</span><strong>{o.daysSinceAccident === null ? '–' : n(o.daysSinceAccident)}</strong><small>{t('comp.hurtAndLost', { hurt: n(o.hurt), days: n(o.lostDays) })}</small></Card>
          </div>
          {o.incidents > 0 && <>
            <Card title={t('comp.byKind')}><ul className="bars wide-names">{o.byKind.map((k) => <li key={k.kind}><span>{t(`comp.kind.${k.kind}`)}</span><i style={{ inlineSize: `${(100 * k.count) / most}%` }} /><b>{n(k.count)}</b></li>)}</ul></Card>
            <Card title={t('comp.byMonth')}><ul className="bars wide-names">{o.months.map((m) => <li key={m.month}><span>{month(m.month)}</span><i style={{ inlineSize: `${(100 * m.count) / mostMonth}%` }} /><b>{n(m.count)}</b></li>)}</ul></Card>
          </>}
          {o.discipline && <Card title={t('comp.tab.cases')}><p>{t('comp.casesYear', { n: o.discipline.total })} · {t('comp.stillOpenN', { n: o.discipline.open })}</p><ul className="requests">{o.discipline.outcomes.map((x) => <li key={x.outcome}><b>{t(`comp.outcome.${x.outcome}`)}</b><span>{n(x.count)}</span></li>)}</ul></Card>}
        </>
      );
    }}</Loaded>
  );
}
