import { useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type AssetData, type AssetDetail, type AssetKind, type AssetList, type AssetOverview, type AssetState, type AssetsWaiting, type Condition, type HeldThing, type Me, type MyAssets, type Named, type OpenReport, type ReportOutcome } from '../api';
import { useI18n } from '../i18n';
import { ImportExcel } from '../importing';
import { MoreInputs, readMore, useMoreFacts } from '../more';
import { Attach, Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Status, Tabs, today, useDelayed, useMessage, useMoney, useSave, useSend, type Choice } from '../ui';

const tones: Record<AssetState, string> = { InStock: 'good', WithPerson: 'info', InRepair: 'wait', Lost: 'bad', Retired: '' };
const states = Object.keys(tones) as AssetState[];
const conditions: Condition[] = ['New', 'Good', 'Worn', 'Damaged'];
const outcomes: ReportOutcome[] = ['NothingToDo', 'Repair', 'WrittenOff', 'Found'];
const value = (form: FormData, key: string) => form.get(key) || null;
const amount = (form: FormData, key: string) => (form.get(key) ? Number(form.get(key)) : null);

function State({ value: state }: { value: AssetState }) {
  const { t } = useI18n();
  return <span className={`status ${tones[state]}`}>{t(`asset.state.${state}`)}</span>;
}

/** What somebody has from the company, with what they may do about it. */
export function Assets() {
  const { t, date } = useI18n();
  const message = useMessage();
  const [params, setParams] = useSearchParams();
  const [asking, setAsking] = useState(params.has('new'));
  const mine = useApi<MyAssets>('/assets/mine');
  const cancel = useSend((id: string) => api.remove(`/assets/requests/${id}`), () => message(t('saved')));
  return (
    <Page title={t('assets')} note={t('assetsNote')}>
      <Loaded query={mine}>{(m) => (
        <>
          <Card title={t('asset.mine')}>{m.things.length === 0 ? <p className="empty">{t('asset.nothing')}</p> : <Things list={m.things} isMine />}</Card>
          <Card title={t('asset.requests')} actions={m.canAsk && m.kinds.length > 0 && <button className="primary" onClick={() => setAsking(true)}>{t('asset.ask')}</button>}>
            {m.requests.length === 0 ? <p className="empty">{t('asset.noRequests')}</p> : (
              <ul className="requests">{m.requests.map((r) => (
                <li key={r.id}>
                  <Link to={`/approvals/${r.requestId}`}>{r.kind}</Link><span>{r.reason}{r.neededBy && ` · ${t('asset.neededBy', { date: date(r.neededBy) })}`}</span>
                  {r.state === 'Submitted' && r.status ? <Status value={r.status} /> : <span className={`status ${r.state === 'Given' ? 'good' : r.state === 'Approved' ? 'wait' : ''}`}>{t(`asset.wish.${r.state}`)}</span>}
                  {r.state === 'Approved' && <button className="link" disabled={cancel.isPending} onClick={() => cancel.mutate(r.id)}>{t('asset.noLonger')}</button>}
                </li>
              ))}</ul>
            )}
            <ErrorNote error={cancel.error} />
          </Card>
          {asking && <WishDialog kinds={m.kinds} start={{ kind: params.get('kind') ?? '', reason: params.get('reason') ?? '', neededBy: null }} onClose={() => { setAsking(false); setParams({}, { replace: true }); }} />}
        </>
      )}</Loaded>
    </Page>
  );
}

/** @param start.kind the id or the name of the kind.
 * @param wishId is given to correct a request that was sent back. */
export function WishDialog({ kinds, start, wishId, onClose }: { kinds?: Named[]; start: { kind: string; reason: string; neededBy: string | null }; wishId?: string; onClose: () => void }) {
  const { t } = useI18n();
  const mine = useApi<MyAssets>('/assets/mine', !kinds);
  const list = kinds ?? mine.data?.kinds ?? [];
  const send = useSave((form) => { const body = { categoryId: form.get('categoryId'), reason: form.get('reason'), neededBy: value(form, 'neededBy') }; return wishId ? api.put(`/assets/requests/${wishId}`, body) : api.post('/assets/requests', body); }, onClose);
  return (
    <FormDialog title={t('asset.ask')} submit={t('submit')} onClose={onClose} error={send.error ?? mine.error} busy={send.isPending || list.length === 0} onSubmit={(form) => send.mutate(form)}>
      <Field label={t('asset.kind')}><select key={list.length} name="categoryId" required defaultValue={list.find((k) => k.id === start.kind || k.name === start.kind)?.id ?? ''}><option value="" disabled>{t('choose')}</option>{list.map((k) => <option key={k.id} value={k.id}>{k.name}</option>)}</select></Field>
      <Field label={t('neededBy')}><input name="neededBy" type="date" min={today()} defaultValue={start.neededBy ?? ''} /></Field>
      <div className="wide"><Field label={t('asset.whyNeeded')}><textarea name="reason" required maxLength={1000} defaultValue={start.reason} /></Field></div>
    </FormDialog>
  );
}

function Things({ list, isMine = false, isKeeper = false }: { list: HeldThing[]; isMine?: boolean; isKeeper?: boolean }) {
  const { t, date } = useI18n();
  const money = useMoney();
  const message = useMessage();
  const [reporting, setReporting] = useState<HeldThing>();
  const confirm = useSend((id: string) => api.post(`/assets/handovers/${id}/confirm`, {}), () => message(t('thanks')));
  const report = useSave((form) => api.post(`/assets/handovers/${reporting!.id}/report`, { kind: form.get('kind'), text: form.get('text') }), () => setReporting(undefined));
  return (
    <>
      <ErrorNote error={confirm.error} />
      <ul className="requests">{list.map((h) => (
        <li key={h.id}>
          {isKeeper ? <Link to={`/assets-admin/${h.assetId}`}>{h.tag}</Link> : <span className="nowrap">{h.tag}</span>}<b>{h.name}</b>
          <span>{[h.kind, h.serial, t('asset.since', { date: date(h.givenOn) }), t(`asset.condition.${h.givenCondition}`), h.givenNote, h.dueBack && !h.returnedOn && t('asset.dueBack', { date: date(h.dueBack) })].filter(Boolean).join(' · ')}</span>
          {h.returnedOn ? <span className="status">{t('asset.returned', { date: date(h.returnedOn) })}</span> : <>{h.state !== 'WithPerson' && <State value={h.state} />}{!h.isConfirmed && <span className="status wait">{t('asset.notConfirmed')}</span>}</>}
          {isMine && !h.returnedOn && <span className="actions">{!h.isConfirmed && <button className="primary" disabled={confirm.isPending} onClick={() => confirm.mutate(h.id)}>{t('asset.haveIt')}</button>}{h.state === 'WithPerson' && h.reports.every((r) => r.outcome) && <button onClick={() => setReporting(h)}>{t('asset.report')}</button>}</span>}
          {h.reports.map((r) => <small key={r.id} className="wide">{t(`asset.report.${r.kind}`)}, {date(r.on)}: {r.text} · {r.outcome ? t(`asset.outcome.${r.outcome}`) : t('asset.beingLookedAt')}{r.answer && `: ${r.answer}`}{r.toPay && ` · ${t(r.paidOn ? 'asset.wasPaid' : 'asset.toPay', { amount: money(r.toPay) })}`}</small>)}
        </li>
      ))}</ul>
      {reporting && (
        <FormDialog title={`${t('asset.report')}: ${reporting.name}`} submit={t('send')} onClose={() => setReporting(undefined)} error={report.error} busy={report.isPending} onSubmit={(form) => report.mutate(form)}>
          <Field label={t('comp.what')}><select name="kind">{(['Damage', 'Loss'] as const).map((k) => <option key={k} value={k}>{t(`asset.report.${k}`)}</option>)}</select></Field>
          <div className="wide"><Field label={t('asset.how')}><textarea name="text" required maxLength={2000} /></Field></div>
        </FormDialog>
      )}
    </>
  );
}

/** For the page of one employee. */
export function EmployeeAssets({ id }: { id: string }) {
  const { t } = useI18n();
  const list = useApi<{ isKeeper: boolean; things: HeldThing[] }>(`/assets/employees/${id}`);
  return <Card title={t('asset.things')}><Loaded query={list}>{(l) => l.things.length === 0 ? <p className="empty">{t('asset.nothing')}</p> : <Things list={l.things} isKeeper={l.isKeeper} />}</Loaded></Card>;
}

const tabs = ['register', 'requests', 'overview', 'kinds'] as const;

export function AssetsAdmin({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const keeps = me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead' || r === 'AssetManager');
  const shown = tabs.filter((x) => keeps || x === 'overview');
  const tab = shown.find((x) => x === params.get('tab')) ?? shown[0];
  return (
    <Page title={t('assetsAdmin')} note={t('assetsAdminNote')}>
      <Tabs names={shown.map((x) => [x, t(`asset.tab.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      {tab === 'register' && <Register />}
      {tab === 'requests' && <Waiting />}
      {tab === 'overview' && <Overview />}
      {tab === 'kinds' && <Kinds />}
    </Page>
  );
}

function Register() {
  const { t, date } = useI18n();
  const navigate = useNavigate();
  const [filter, setFilter] = useState({ state: '', categoryId: '', search: '', notSeenSince: '' });
  const [due, setDue] = useState(false);
  const [page, setPage] = useState(1);
  const [open, setOpen] = useState<'add' | 'import' | 'count'>();
  const search = useDelayed(filter.search);
  const query = new URLSearchParams(Object.entries({ ...filter, search, due: due ? 'true' : '' }).filter(([, v]) => v));
  const list = useApi<AssetList>(`/assets?${query}&page=${page}`);
  const set = (part: Partial<typeof filter>) => { setFilter({ ...filter, ...part }); setPage(1); };
  return (
    <Card title={t('asset.tab.register')} actions={<><button onClick={() => download(`/assets/register.xlsx?${query}`, 'assets.xlsx')}>{t('excel')}</button><Link className="button" to={`/assets-admin/labels?${query}`}>{t('asset.labels')}</Link><Link className="button" to="/assets-admin/count">{t('asset.countHere')}</Link><button onClick={() => setOpen('count')}>{t('asset.count')}</button><button onClick={() => setOpen('import')}>{t('importExcel')}</button><button className="primary" onClick={() => setOpen('add')}>{t('asset.add')}</button></>}>
      <div className="filters">
        <Field label={t('asset.search')}><input type="search" value={filter.search} onChange={(e) => set({ search: e.target.value })} /></Field>
        <Field label={t('asset.kind')}><select value={filter.categoryId} onChange={(e) => set({ categoryId: e.target.value })}><option value="">{t('all')}</option>{list.data?.kinds.map((k) => <option key={k.id} value={k.id}>{k.name}</option>)}</select></Field>
        <Field label={t('state')}><select value={filter.state} onChange={(e) => set({ state: e.target.value })}><option value="">{t('asset.allInUse')}</option>{states.map((s) => <option key={s} value={s}>{t(`asset.state.${s}`)}</option>)}</select></Field>
        <Field label={t('asset.notSeenSince')}><input type="date" max={today()} value={filter.notSeenSince} onChange={(e) => set({ notSeenSince: e.target.value })} /></Field>
        <label className="check"><input type="checkbox" checked={due} onChange={(e) => { setDue(e.target.checked); setPage(1); }} />{t('asset.serviceDue')}</label>
      </div>
      <Loaded query={list}>{(l) => l.items.length === 0 ? <p className="empty">{t('asset.noneFound')}</p> : (
        <>
          <p className="hint">{t('asset.foundN', { n: l.total })}</p>
          <div className="scroll"><table>
            <thead><tr><th>{t('asset.tag')}</th><th>{t('name')}</th><th>{t('state')}</th><th>{t('asset.where')}</th><th>{t('asset.nextService')}</th><th>{t('asset.warranty')}</th></tr></thead>
            <tbody>{l.items.map((a) => (
              <tr key={a.id}><td className="nowrap"><Link to={`/assets-admin/${a.id}`}>{a.tag}</Link></td><td><b>{a.name}</b><br /><small>{[a.kind, a.serial].filter(Boolean).join(' · ')}</small></td><td><State value={a.state} /></td><td>{a.holder ?? a.place ?? '–'}</td>
                <td>{a.nextService ? <>{date(a.nextService)} {a.nextService <= today() && <span className="status bad">{t('asset.due')}</span>}</> : '–'}</td><td>{a.warrantyUntil ? date(a.warrantyUntil) : '–'}</td></tr>
            ))}</tbody>
          </table></div>
          <Pager total={l.total} size={l.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {open === 'add' && <AssetDialog kinds={list.data?.kinds.filter((k) => !k.isRetired) ?? []} onClose={() => setOpen(undefined)} onSaved={(id) => navigate(`/assets-admin/${id}`)} />}
      {open === 'import' && <ImportExcel path="/assets" onClose={() => setOpen(undefined)} />}
      {open === 'count' && <CountDialog onClose={() => setOpen(undefined)} />}
    </Card>
  );
}

function AssetDialog({ kinds, asset, onClose, onSaved }: { kinds?: Named[]; asset?: AssetDetail; onClose: () => void; onSaved?: (id: string) => void }) {
  const { t } = useI18n();
  const d: Partial<AssetData> = asset?.data ?? {};
  const save = useSave((form) => {
    const data = { name: form.get('name'), serial: value(form, 'serial'), boughtOn: value(form, 'boughtOn'), price: amount(form, 'price'), supplier: value(form, 'supplier'), warrantyUntil: value(form, 'warrantyUntil'), place: value(form, 'place'), note: value(form, 'note'), more: readMore('assetMore', form) };
    return asset ? api.put<{ id: string }>(`/assets/${asset.id}`, { data, nextService: value(form, 'nextService') }) : api.post<{ id: string }>('/assets', { categoryId: form.get('categoryId'), tag: value(form, 'tag'), data });
  }, (r) => { onClose(); onSaved?.(r.id); });
  return (
    <FormDialog title={t(asset ? 'asset.change' : 'asset.add')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      {kinds && <Field label={t('asset.kind')}><select name="categoryId" required defaultValue=""><option value="" disabled>{t('choose')}</option>{kinds.map((k) => <option key={k.id} value={k.id}>{k.name}</option>)}</select></Field>}
      {kinds && <Field label={t('asset.tag')}><input name="tag" maxLength={40} placeholder={t('asset.tagAuto')} /></Field>}
      <Field label={t('name')}><input name="name" required maxLength={200} defaultValue={d.name} /></Field>
      <Field label={t('asset.serial')}><input name="serial" maxLength={100} defaultValue={d.serial ?? ''} /></Field>
      <Field label={t('asset.boughtOn')}><input name="boughtOn" type="date" max={today()} defaultValue={d.boughtOn ?? ''} /></Field>
      <Field label={t('asset.price')}><input name="price" type="number" min={0} step="0.01" defaultValue={d.price ?? ''} /></Field>
      <Field label={t('asset.supplier')}><input name="supplier" maxLength={200} defaultValue={d.supplier ?? ''} /></Field>
      <Field label={t('asset.warranty')}><input name="warrantyUntil" type="date" defaultValue={d.warrantyUntil ?? ''} /></Field>
      <Field label={t('asset.place')}><input name="place" maxLength={200} defaultValue={d.place ?? ''} /></Field>
      {asset && <Field label={t('asset.nextService')}><input name="nextService" type="date" defaultValue={asset.nextService ?? ''} /></Field>}
      <MoreInputs form="assetMore" start={d.more} />
      <div className="wide"><Field label={t('note')}><input name="note" maxLength={1000} defaultValue={d.note ?? ''} /></Field></div>
    </FormDialog>
  );
}

/** For counting what is really there: the tags are typed, pasted or read by a scanner that types. */
function CountDialog({ onClose }: { onClose: () => void }) {
  const { t } = useI18n();
  const [seen, setSeen] = useState<{ seen: number; unknown: string[] }>();
  const send = useSend((form: FormData) => api.post<{ seen: number; unknown: string[] }>('/assets/seen', { tags: form.get('tags'), place: value(form, 'place') }), setSeen);
  return (
    <FormDialog title={t('asset.count')} submit={t('save')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
      <p className="wide hint">{t('asset.countNote')}</p>
      <div className="wide"><Field label={t('asset.tags')}><textarea name="tags" className="big" required maxLength={60000} autoComplete="off" spellCheck={false} /></Field></div>
      <Field label={t('asset.placeSeen')}><input name="place" maxLength={200} /></Field>
      {seen && <p className="wide notice" role="status">{t('asset.seenN', { n: seen.seen })}{seen.unknown.length > 0 && ` ${t('asset.unknownTags')}: ${seen.unknown.join(', ')}`}</p>}
    </FormDialog>
  );
}

export function AssetPage() {
  const { id } = useParams();
  const { t, date, time } = useI18n();
  const more = useMoreFacts();
  const money = useMoney();
  const [params] = useSearchParams();
  const [open, setOpen] = useState<'edit' | 'give' | 'back' | 'service' | 'done' | 'end' | undefined>(params.get('wish') ? 'give' : undefined);
  const detail = useApi<AssetDetail>(`/assets/${id}`);
  const attach = useSend((file: File) => { const form = new FormData(); form.append('file', file); return api.post(`/assets/${id}/files`, form); });
  const drop = useSend((file: string) => api.remove(`/assets/${id}/files/${file}`));
  const found = useSend(() => api.post(`/assets/${id}/found`, {}));
  return (
    <Loaded query={detail}>{(a) => (
      <Page title={`${a.tag}: ${a.data.name}`} note={<>{a.kind} <State value={a.state} /></>} actions={<>
        <Link to="/assets-admin">{t('asset.toRegister')}</Link>
        {a.state !== 'Retired' && <button onClick={() => setOpen('edit')}>{t('edit')}</button>}
        {(a.state === 'InStock' || a.state === 'WithPerson') && <button onClick={() => setOpen('service')}>{t('asset.toService')}</button>}
        {a.state === 'InStock' && <button className="primary" onClick={() => setOpen('give')}>{t('asset.give')}</button>}
        {a.state === 'WithPerson' && <button className="primary" onClick={() => setOpen('back')}>{t('asset.takeBack')}</button>}
        {a.state === 'InRepair' && <button className="primary" onClick={() => setOpen('done')}>{t('asset.serviceDone')}</button>}
        {a.state === 'Lost' && <button className="primary" disabled={found.isPending} onClick={() => found.mutate(undefined)}>{t('asset.wasFound')}</button>}
        {(a.state === 'InStock' || a.state === 'Lost') && <button className="danger" onClick={() => setOpen('end')}>{t('asset.end')}</button>}
      </>}>
        <ErrorNote error={attach.error ?? drop.error ?? found.error} />
        {a.endedOn && <p className="notice">{t('asset.endedOn', { date: date(a.endedOn), why: a.endedWhy! })}</p>}
        <Card>
          <Facts items={[
            [t('asset.holder'), a.holderId && <Link to={`/employees/${a.holderId}`}>{a.holder}</Link>], [t('asset.place'), a.data.place], [t('asset.serial'), a.data.serial], [t('asset.boughtOn'), a.data.boughtOn && date(a.data.boughtOn)], [t('asset.price'), a.data.price !== null && money(a.data.price)],
            [t('asset.bookValue'), a.bookValue !== null && money(a.bookValue)], [t('asset.serviceCost'), a.serviceCost > 0 && money(a.serviceCost)], [t('asset.supplier'), a.data.supplier], [t('asset.warranty'), a.data.warrantyUntil && date(a.data.warrantyUntil)], [t('asset.nextService'), a.nextService && date(a.nextService)], ...more('assetMore', a.data.more),
            [t('asset.lastSeen'), a.seenOn && `${date(a.seenOn)}, ${a.seenBy}`], [t('note'), a.data.note],
          ]} />
        </Card>
        {a.reports.length > 0 && <Card title={t('asset.reports')}><Reports list={a.reports} /></Card>}
        <Card title={t('asset.whoHadIt')}>
          {a.handovers.length === 0 ? <p className="empty">{t('asset.nobodyHadIt')}</p> : (
            <ul className="requests">{a.handovers.map((h) => (
              <li key={h.id}><Link to={`/employees/${h.employmentId}`}>{h.name}</Link><span>{date(h.givenOn)} – {h.returnedOn ? date(h.returnedOn) : t('today')} · {t('asset.givenBy', { name: h.givenBy })}, {t(`asset.condition.${h.givenCondition}`)}{h.givenNote && ` (${h.givenNote})`}
                {h.returnedCondition && ` · ${t('asset.backWith', { name: h.returnedTo! })}, ${t(`asset.condition.${h.returnedCondition}`)}${h.returnedNote ? ` (${h.returnedNote})` : ''}`}{h.dueBack && !h.returnedOn && ` · ${t('asset.dueBack', { date: date(h.dueBack) })}`}</span>
                <span className={`status ${h.confirmedAt ? 'good' : 'wait'}`}>{h.confirmedAt ? t('asset.confirmedAt', { at: time(h.confirmedAt) }) : t('asset.notConfirmed')}</span></li>
            ))}</ul>
          )}
        </Card>
        <Card title={t('asset.visits')}>
          {a.visits.length === 0 ? <p className="empty">{t('asset.noVisits')}</p> : (
            <ul className="requests">{a.visits.map((v) => <li key={v.id}><b>{t(`asset.visit.${v.kind}`)}</b><span>{date(v.from)}{v.to && ` – ${date(v.to)}`}{v.by && ` · ${v.by}`} · {v.text}{v.result && ` · ${v.result}`}</span>{v.cost !== null && <b>{money(v.cost)}</b>}{!v.to && <span className="status wait">{t('asset.stillThere')}</span>}</li>)}</ul>
          )}
        </Card>
        <Card title={t('asset.papers')} actions={<Attach text={t('eng.attach')} busy={attach.isPending} onFile={(file) => attach.mutate(file)} />}>
          {a.files.length === 0 ? <p className="empty">{t('asset.noPapers')}</p> : <ul className="requests">{a.files.map((f) => <li key={f.id}><button className="link" onClick={() => download(`/assets/${a.id}/files/${f.id}`, f.name)}>{f.name}</button><button className="link" disabled={drop.isPending} onClick={() => drop.mutate(f.id)}>{t('remove')}</button></li>)}</ul>}
        </Card>
        {open === 'edit' && <AssetDialog asset={a} onClose={() => setOpen(undefined)} />}
        {open === 'give' && a.state === 'InStock' && <GiveDialog asset={a} wishId={params.get('wish')} person={params.get('for') ? { id: params.get('for')!, name: params.get('name') ?? '–' } : null} onClose={() => setOpen(undefined)} />}
        {(open === 'back' || open === 'service' || open === 'done' || open === 'end') && <MoveDialog asset={a} what={open} onClose={() => setOpen(undefined)} />}
      </Page>
    )}</Loaded>
  );
}

function GiveDialog({ asset, wishId, person: start, onClose }: { asset: AssetDetail; wishId: string | null; person: Choice | null; onClose: () => void }) {
  const { t } = useI18n();
  const [person, setPerson] = useState(start);
  const save = useSave((form) => api.post(`/assets/${asset.id}/give`, { employmentId: person!.id, on: form.get('on'), condition: form.get('condition'), note: value(form, 'note'), dueBack: value(form, 'dueBack'), wishId }), onClose);
  return (
    <FormDialog title={`${t('asset.give')}: ${asset.tag}`} submit={t('asset.give')} onClose={onClose} error={save.error} busy={save.isPending || !person} onSubmit={(form) => save.mutate(form)}>
      <PersonPicker label={t('employee')} value={person} onChange={setPerson} disabled={!!wishId} />
      <Field label={t('date')}><input name="on" type="date" required max={today()} defaultValue={today()} /></Field>
      <Conditions />
      <Field label={t('asset.dueBackIfAny')}><input name="dueBack" type="date" min={today()} /></Field>
      <div className="wide"><Field label={t('asset.withIt')}><input name="note" maxLength={500} /></Field></div>
      <p className="wide hint">{t('asset.giveNote')}</p>
    </FormDialog>
  );
}

function Conditions() {
  const { t } = useI18n();
  return <Field label={t('asset.condition')}><select name="condition" defaultValue="Good">{conditions.map((c) => <option key={c} value={c}>{t(`asset.condition.${c}`)}</option>)}</select></Field>;
}

function MoveDialog({ asset, what, onClose }: { asset: AssetDetail; what: 'back' | 'service' | 'done' | 'end'; onClose: () => void }) {
  const { t } = useI18n();
  const money = useMoney();
  const path = `/assets/${asset.id}`;
  const title = t(({ back: 'asset.takeBack', service: 'asset.toService', done: 'asset.serviceDone', end: 'asset.end' } as const)[what]);
  const save = useSave((form) => ({
    back: () => api.post(`${path}/take-back`, { on: form.get('on'), condition: form.get('condition'), note: value(form, 'note'), place: value(form, 'place') }),
    service: () => api.post(`${path}/service`, { kind: form.get('kind'), from: form.get('on'), by: value(form, 'by'), text: form.get('text') }),
    done: () => api.post(`${path}/service/done`, { to: form.get('on'), cost: amount(form, 'cost'), result: value(form, 'result') }),
    end: () => api.post(`${path}/end`, { why: form.get('why') }),
  })[what](), onClose);
  return (
    <FormDialog title={`${title}: ${asset.tag}`} submit={title} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      {what !== 'end' && <Field label={t('date')}><input name="on" type="date" required max={today()} defaultValue={today()} /></Field>}
      {what === 'back' && <><Conditions /><Field label={t('asset.place')}><input name="place" maxLength={200} defaultValue={asset.data.place ?? ''} /></Field><div className="wide"><Field label={t('note')}><input name="note" maxLength={500} /></Field></div></>}
      {what === 'service' && <>
        <Field label={t('kind')}><select name="kind">{(['Service', 'Repair'] as const).map((k) => <option key={k} value={k}>{t(`asset.visit.${k}`)}</option>)}</select></Field>
        <Field label={t('asset.workshop')}><input name="by" maxLength={200} /></Field><div className="wide"><Field label={t('asset.whatToDo')}><input name="text" required maxLength={1000} /></Field></div>
      </>}
      {what === 'done' && <><Field label={t('asset.cost')}><input name="cost" type="number" min={0} step="0.01" /></Field><div className="wide"><Field label={t('result')}><input name="result" maxLength={1000} /></Field></div></>}
      {what === 'end' && <><p className="wide">{t('asset.endNote')}{asset.bookValue ? ` ${t('asset.bookValueLeft', { amount: money(asset.bookValue) })}` : ''}</p><div className="wide"><Field label={t('reason')}><input name="why" required maxLength={500} placeholder={t('asset.endExamples')} /></Field></div></>}
    </FormDialog>
  );
}

function Reports({ list, withAsset = false }: { list: OpenReport[]; withAsset?: boolean }) {
  const { t, date } = useI18n();
  const money = useMoney();
  const [settling, setSettling] = useState<OpenReport>();
  const [outcome, setOutcome] = useState<ReportOutcome>('Repair');
  const paid = useSend((id: string) => api.post(`/assets/reports/${id}/paid`, {}));
  const settle = useSave((form) => api.post(`/assets/reports/${settling!.id}/settle`, { outcome, answer: value(form, 'answer'), toPay: amount(form, 'toPay') }), () => setSettling(undefined));
  return (
    <>
      <ErrorNote error={paid.error} />
      <ul className="requests">{list.map((r) => (
        <li key={r.id}>
          {withAsset && <Link to={`/assets-admin/${r.assetId}`}>{r.tag}</Link>}<b>{t(`asset.report.${r.kind}`)}</b><span>{date(r.on)} · {r.name}{withAsset && ` · ${r.asset}`}: {r.text}{r.answer && ` · ${r.answer}`}</span>
          {r.outcome ? <span className="status good">{t(`asset.outcome.${r.outcome}`)}</span> : <span className="status wait">{t('asset.open')}</span>}
          {r.toPay && <span className={`status ${r.paidOn ? 'good' : 'bad'}`}>{t(r.paidOn ? 'asset.wasPaid' : 'asset.toPay', { amount: money(r.toPay) })}</span>}
          {!r.outcome && r.canSettle && <button onClick={() => { setSettling(r); setOutcome(r.kind === 'Loss' ? 'WrittenOff' : 'Repair'); }}>{t('asset.settle')}</button>}
          {r.toPay && !r.paidOn && r.canSettle && <button disabled={paid.isPending} onClick={() => paid.mutate(r.id)}>{t('asset.markPaid')}</button>}
        </li>
      ))}</ul>
      {settling && (
        <FormDialog title={`${t('asset.settle')}: ${settling.tag}`} submit={t('save')} onClose={() => setSettling(undefined)} error={settle.error} busy={settle.isPending} onSubmit={(form) => settle.mutate(form)}>
          <Field label={t('asset.outcome')}><select value={outcome} onChange={(e) => setOutcome(e.target.value as ReportOutcome)}>{outcomes.map((o) => <option key={o} value={o}>{t(`asset.outcome.${o}`)}</option>)}</select></Field>
          <Field label={t('asset.personPays')}><input name="toPay" type="number" min={0} step="0.01" /></Field>
          <div className="wide"><Field label={t('asset.answer')}><input name="answer" maxLength={1000} /></Field></div>
          <p className="wide hint">{t('asset.payNote')}</p>
        </FormDialog>
      )}
    </>
  );
}

function Waiting() {
  const { t, date } = useI18n();
  const message = useMessage();
  const list = useApi<AssetsWaiting>('/assets/waiting');
  const drop = useSend((id: string) => api.remove(`/assets/waiting/requests/${id}`), () => message(t('saved')));
  return (
    <Loaded query={list}>{(w) => (
      <>
        <Card title={t('asset.toGive')}>
          <ErrorNote error={drop.error} />
          {w.requests.length === 0 ? <p className="empty">{t('asset.nothingToGive')}</p> : (
            <ul className="requests">{w.requests.map((r) => (
              <li key={r.id}><b>{r.name}</b><span>{r.kind} · {r.reason}{r.neededBy && ` · ${t('asset.neededBy', { date: date(r.neededBy) })}`}</span>
                {r.inStock.length > 0 ? <GiveOne request={r} /> : <span className="status bad">{t('asset.noneInStock')}</span>}<button className="link" disabled={drop.isPending} onClick={() => drop.mutate(r.id)}>{t('asset.dropWish')}</button></li>
            ))}</ul>
          )}
        </Card>
        <Card title={t('asset.reports')}>{w.reports.length === 0 ? <p className="empty">{t('asset.noReports')}</p> : <Reports list={w.reports} withAsset />}</Card>
      </>
    )}</Loaded>
  );
}

function GiveOne({ request: r }: { request: AssetsWaiting['requests'][number] }) {
  const { t } = useI18n();
  const [choice, setChoice] = useState(r.inStock[0].id);
  return <span className="actions"><select className="fit-content" aria-label={t('asset.whichOne')} value={choice} onChange={(e) => setChoice(e.target.value)}>{r.inStock.map((a) => <option key={a.id} value={a.id}>{a.tag} · {a.name}</option>)}</select><Link className="button primary" to={`/assets-admin/${choice}?${new URLSearchParams({ wish: r.id, for: r.employmentId, name: r.name ?? '' })}`}>{t('asset.give')}</Link></span>;
}

function Overview() {
  const { t, n } = useI18n();
  const money = useMoney();
  const data = useApi<AssetOverview>('/assets/overview');
  return (
    <Loaded query={data}>{(o) => (
      <>
        <div className="kpis">
          <Card><span>{t('asset.all')}</span><strong>{n(o.count)}</strong><small>{t('asset.stockAndPeople', { stock: n(o.inStock), people: n(o.withPeople) })}</small></Card>
          <Card><span>{t('asset.bookValue')}</span><strong>{money(o.bookValue)}</strong><small>{t('asset.boughtFor', { amount: money(o.price) })}</small></Card>
          <Card><span>{t('asset.serviceDue')}</span><strong>{n(o.serviceDue)}</strong><small>{t('asset.repairAndLost', { repair: n(o.inRepair), lost: n(o.lost) })}</small></Card>
          <Card><span>{t('asset.serviceCostYear')}</span><strong>{money(o.serviceCost)}</strong><small>{t('asset.warrantyEnding', { n: o.warrantyEnding })}</small></Card>
        </div>
        {o.unconfirmed > 0 && <p className="notice">{t('asset.unconfirmedN', { n: o.unconfirmed })}</p>}
        <Card title={t('asset.byKind')}>
          <div className="scroll"><table><thead><tr><th>{t('asset.kind')}</th><th className="num">{t('asset.count.n')}</th><th className="num">{t('asset.state.InStock')}</th><th className="num">{t('asset.price')}</th><th className="num">{t('asset.bookValue')}</th></tr></thead>
            <tbody>{o.kinds.map((k) => <tr key={k.key}><td><b>{k.name}</b></td><td className="num">{n(k.count)}</td><td className="num">{n(k.inStock)}</td><td className="num">{money(k.price)}</td><td className="num">{money(k.bookValue)}</td></tr>)}</tbody></table></div>
        </Card>
      </>
    )}</Loaded>
  );
}

function Kinds() {
  const { t, n } = useI18n();
  const [editing, setEditing] = useState<{ id: string; data: AssetKind } | 'new'>();
  const list = useApi<{ id: string; data: AssetKind }[]>('/assets/categories');
  const d = editing === 'new' ? undefined : editing?.data;
  const save = useSave((form) => {
    const body = { name: form.get('name'), nameBn: value(form, 'nameBn'), prefix: form.get('prefix'), isReturned: form.has('isReturned'), canBeAsked: form.has('canBeAsked'), serviceMonths: amount(form, 'serviceMonths'), lifeMonths: amount(form, 'lifeMonths'), isRetired: form.has('isRetired') };
    return editing === 'new' ? api.post('/assets/categories', body) : api.put(`/assets/categories/${editing!.id}`, body);
  }, () => setEditing(undefined));
  const months = (value: number | null) => (value ? t('asset.monthsN', { n: value }) : '–');
  return (
    <Card title={t('asset.tab.kinds')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('asset.newKind')}</button>}>
      <p className="hint">{t('asset.kindsNote')}</p>
      <Loaded query={list}>{(all) => (
        <div className="scroll"><table><thead><tr><th>{t('name')}</th><th>{t('asset.prefix')}</th><th>{t('asset.canBeAsked')}</th><th>{t('asset.isReturned')}</th><th>{t('asset.serviceEvery')}</th><th>{t('asset.life')}</th><th /></tr></thead>
          <tbody>{all.map((k) => <tr key={k.id}><td><b>{k.data.name}</b> {k.data.isRetired && <span className="status">{t('notUsed')}</span>}<br /><small lang="bn">{k.data.nameBn}</small></td><td>{k.data.prefix}</td><td>{t(k.data.canBeAsked ? 'yes' : 'no')}</td><td>{t(k.data.isReturned ? 'yes' : 'no')}</td><td>{months(k.data.serviceMonths)}</td><td>{months(k.data.lifeMonths)}</td><td><button className="link" onClick={() => setEditing(k)}>{t('edit')}</button></td></tr>)}</tbody></table></div>
      )}</Loaded>
      {editing && (
        <FormDialog title={t(d ? 'asset.kind' : 'asset.newKind')} submit={t('save')} onClose={() => { setEditing(undefined); save.reset(); }} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Field label={t('nameEn')}><input name="name" required maxLength={100} defaultValue={d?.name} /></Field><Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={100} defaultValue={d?.nameBn ?? ''} /></Field>
          <Field label={t('asset.prefix')}><input name="prefix" required maxLength={6} pattern="[A-Za-z]{2,6}" defaultValue={d?.prefix} /></Field>
          <Field label={t('asset.serviceEvery')}><input name="serviceMonths" type="number" min={1} max={120} defaultValue={d?.serviceMonths ?? ''} /></Field><Field label={t('asset.life')}><input name="lifeMonths" type="number" min={1} max={600} defaultValue={d?.lifeMonths ?? ''} /></Field>
          <div className="wide"><Check name="isReturned" on={d?.isReturned ?? true}>{t('asset.isReturnedNote')}</Check><Check name="canBeAsked" on={d?.canBeAsked}>{t('asset.canBeAskedNote')}</Check>{d && <Check name="isRetired" on={d.isRetired}>{t('notUsed')}</Check>}</div>
          <p className="wide hint">{t('asset.lifeNote', { n: n(12) })}</p>
        </FormDialog>
      )}
    </Card>
  );
}
