import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type AccessLog, type AudienceRule, type CompanyDocument, type CompanyDocuments, type DataRequest, type LegalHold, type Me, type Retention, type TrainingSetup } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Tabs, addDays, today, useDelayed, useMessage, useSave, useSend, type Choice } from '../ui';
import { AudienceForm, isSomebody, nobody } from './Audience';
import { LetterDesk, MyLetterList, Templates } from './Letters';

type Row = CompanyDocuments['items'][number];
const isHr = (me: Me) => me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead');

export function Documents({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const tab = (me.employmentId && (['letters', 'data'] as const).find((x) => x === params.get('tab'))) || 'documents';
  return (
    <Page title={t('doc.title')} note={t('doc.note')} actions={isHr(me) && <Link className="button" to="/documents-admin">{t('doc.manage')}</Link>}>
      {me.employmentId && <Tabs names={[['documents', t('doc.tab.documents')], ['letters', t('doc.tab.myLetters')], ['data', t('doc.tab.data')]]} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />}
      {tab === 'letters' ? <MyLetterList /> : tab === 'data' ? <DataRequests isMine /> : <Shelf />}
    </Page>
  );
}

function Shelf() {
  const { t, date } = useI18n();
  const [search, setSearch] = useState('');
  const list = useApi<CompanyDocuments>('/documents');
  const words = search.trim().toLocaleLowerCase();
  return (
    <Loaded query={list}>{(l) => {
      const shown = l.items.filter((d) => !d.isRetired && d.current && (!words || [d.title, d.folder, d.about].some((x) => x?.toLocaleLowerCase().includes(words))));
      return (
        <>
          <div className="filters"><Field label={t('doc.search')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field></div>
          {shown.length === 0 && <Card><p className="empty">{t('doc.none')}</p></Card>}
          {byFolder(shown).map(([folder, items]) => (
            <Card key={folder} title={folder || t('doc.noFolder')}>
              <ul className="requests">{items.map((d) => (
                <li key={d.id}><button className="link" onClick={() => download(`/documents/${d.id}/file`, d.current!.fileName)}>{d.title}</button><span>{d.about}</span><small>{t('doc.versionSince', { n: d.current!.number, date: date(d.current!.since) })}</small></li>
              ))}</ul>
            </Card>
          ))}
        </>
      );
    }}</Loaded>
  );
}

function byFolder(rows: Row[]) {
  const found = new Map<string, Row[]>();
  for (const d of rows) found.set(d.folder ?? '', [...(found.get(d.folder ?? '') ?? []), d]);
  return [...found];
}

const tabs = ['letters', 'templates', 'documents', 'ending', 'log', 'requests', 'retention'] as const;

export function DocumentsAdmin({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const shown = tabs.filter((x) => x !== 'retention' || me.roles.includes('HrHead'));
  const tab = shown.find((x) => x === params.get('tab')) ?? 'letters';
  return (
    <Page title={t('doc.admin')} note={t('doc.adminNote')}>
      <Tabs names={shown.map((x) => [x, t(`doc.tab.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      {tab === 'letters' && <LetterDesk />}
      {tab === 'templates' && <Templates />}
      {tab === 'documents' && <Cabinet />}
      {tab === 'ending' && <Ending />}
      {tab === 'log' && <Log />}
      {tab === 'requests' && <DataRequests />}
      {tab === 'retention' && <Keeping />}
    </Page>
  );
}

function Cabinet() {
  const { t, date } = useI18n();
  const [editing, setEditing] = useState<string>();
  const list = useApi<CompanyDocuments>('/documents');
  return (
    <Card title={t('doc.tab.documents')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('doc.new')}</button>}>
      <Loaded query={list}>{(l) => l.items.length === 0 ? <p className="empty">{t('doc.none')}</p> : (
        <div className="scroll"><table>
          <thead><tr><th>{t('doc.name')}</th><th>{t('doc.folder')}</th><th>{t('doc.version')}</th><th>{t('doc.reviewOn')}</th></tr></thead>
          <tbody>{l.items.map((d) => (
            <tr key={d.id}><td><button className="link" onClick={() => setEditing(d.id)}>{d.title}</button> {d.isRetired && <span className="status">{t('notUsed')}</span>}</td><td>{d.folder ?? '–'}</td>
              <td>{d.current ? t('doc.versionSince', { n: d.current.number, date: date(d.current.since) }) : <span className="status wait">{t('doc.noFile')}</span>}</td><td>{d.reviewOn ? <>{date(d.reviewOn)} {d.reviewOn <= today() && <span className="status bad">{t('doc.reviewNow')}</span>}</> : '–'}</td></tr>
          ))}</tbody>
        </table></div>
      )}</Loaded>
      {editing === 'new' && <DocumentDialog folders={folders(list.data)} onClose={() => setEditing(undefined)} onMade={setEditing} />}
      {editing && editing !== 'new' && <OneDocument key={editing} id={editing} folders={folders(list.data)} onClose={() => setEditing(undefined)} />}
    </Card>
  );
}

const folders = (list?: CompanyDocuments) => [...new Set(list?.items.map((d) => d.folder).filter((f) => f !== null))];

function OneDocument({ id, folders, onClose }: { id: string; folders: string[]; onClose: () => void }) {
  const document = useApi<CompanyDocument>(`/documents/${id}`);
  return document.data ? <DocumentDialog document={document.data} folders={folders} onClose={onClose} /> : <ErrorNote error={document.error} />;
}

function DocumentDialog({ document, folders, onClose, onMade }: { document?: CompanyDocument; folders: string[]; onClose: () => void; onMade?: (id: string) => void }) {
  const { t, time } = useI18n();
  const message = useMessage();
  const [audience, setAudience] = useState<AudienceRule>(document?.data.audience ?? { ...nobody, everyone: true });
  const [file, setFile] = useState<File>();
  const setup = useApi<TrainingSetup>('/training/setup');
  const d = document?.data;
  const save = useSave(async (form) => {
    const body = { title: form.get('title'), titleBn: form.get('titleBn') || null, folder: form.get('folder') || null, about: form.get('about') || null, audience, reviewOn: form.get('reviewOn') || null, isRetired: form.has('isRetired') };
    return document ? api.put<{ id: string }>(`/documents/${document.id}`, body) : api.post<{ id: string }>('/documents', body);
  }, (r) => (document ? onClose() : onMade?.(r.id)));
  const add = useSend((form: FormData) => api.post(`/documents/${document!.id}/versions`, form), () => { message(t('saved')); setFile(undefined); });
  return (
    <FormDialog title={d?.title ?? t('doc.new')} submit={t(document ? 'save' : 'doc.saveThenFile')} onClose={onClose} error={save.error ?? setup.error} busy={save.isPending || !isSomebody(audience)} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('help.titleEn')}><input name="title" required maxLength={200} defaultValue={d?.title} /></Field>
      <Field label={t('help.titleBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={d?.titleBn ?? ''} /></Field>
      <Field label={t('doc.folder')}><input name="folder" maxLength={100} list="folders" defaultValue={d?.folder ?? ''} /></Field>
      <datalist id="folders">{folders.map((f) => <option key={f} value={f} />)}</datalist>
      <Field label={t('doc.reviewOn')}><input name="reviewOn" type="date" defaultValue={d?.reviewOn ?? ''} /></Field>
      <div className="wide"><Field label={t('doc.about')}><input name="about" maxLength={1000} defaultValue={d?.about ?? ''} /></Field></div>
      {document && (
        <section className="wide">
          <h3>{t('doc.versions')}</h3>
          <p className="hint">{t('doc.openedBy', { n: document.opened })}</p>
          {document.versions.length === 0 ? <p className="notice">{t('doc.noFileYet')}</p> : <ul className="requests">{document.versions.map((v) => (
            <li key={v.number}><button type="button" className="link" onClick={() => download(`/documents/${document.id}/file?version=${v.number}`, v.fileName)}>{t('doc.versionN', { n: v.number })}</button><span>{v.fileName}{v.note && ` · ${v.note}`}</span><small>{v.addedBy}, {time(v.at)}</small></li>
          ))}</ul>}
          <NewVersion key={document.versions.length} file={file} onFile={setFile} busy={add.isPending} onSend={(note, tell) => { const form = new FormData(); form.append('file', file!); form.append('note', note); form.append('tell', String(tell)); add.mutate(form); }} />
          <ErrorNote error={add.error} />
        </section>
      )}
      <fieldset className="wide"><legend>{t('doc.whoMayRead')}</legend>{setup.data && <AudienceForm value={audience} onChange={setAudience} setup={setup.data} />}</fieldset>
      {document && <div className="wide"><Check name="isRetired" on={d!.isRetired}>{t('doc.notUsed')}</Check></div>}
    </FormDialog>
  );
}

/** Inside another form, so it is not one itself. */
function NewVersion({ file, onFile, busy, onSend }: { file?: File; onFile: (file?: File) => void; busy: boolean; onSend: (note: string, tell: boolean) => void }) {
  const { t } = useI18n();
  const [note, setNote] = useState('');
  const [tell, setTell] = useState(true);
  return (
    <div className="filters">
      <Field label={t('doc.newVersion')}><input type="file" accept=".pdf,.docx,.xlsx,.txt,.jpg,.jpeg,.png" onChange={(e) => onFile(e.target.files?.[0])} /></Field>
      {file && <><Field label={t('doc.whatChanged')}><input maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} /></Field>
        <label className="check"><input type="checkbox" checked={tell} onChange={(e) => setTell(e.target.checked)} />{t('doc.tellReaders')}</label>
        <button type="button" className="primary" disabled={busy} onClick={() => onSend(note, tell)}>{t(busy ? 'eng.sending' : 'doc.addVersion')}</button></>}
    </div>
  );
}

function Ending() {
  const { t, date } = useI18n();
  const list = useApi<CompanyDocuments>('/documents');
  return (
    <Card title={t('doc.tab.ending')}>
      <p className="hint">{t('doc.endingNote')}</p>
      <Loaded query={list}>{({ ending }) => ending.length === 0 ? <p className="empty">{t('doc.nothingEnds')}</p> : (
        <div className="scroll"><table><thead><tr><th>{t('employee')}</th><th>{t('doc.paper')}</th><th>{t('doc.endsOn')}</th></tr></thead>
          <tbody>{ending.map((p, i) => <tr key={i}><td><Link to={`/employees/${p.employmentId}?tab=documents`}>{p.name}</Link></td><td><b>{p.title}</b><br /><small>{t(`document.${p.kind}`)}</small></td><td>{date(p.endsOn)} <span className={`status ${p.endsOn < today() ? 'bad' : p.endsOn <= addDays(today(), 30) ? 'wait' : ''}`}>{p.endsOn < today() ? t('doc.ended') : t('doc.endsSoon')}</span></td></tr>)}</tbody></table></div>
      )}</Loaded>
    </Card>
  );
}

function Log() {
  const { t, time } = useI18n();
  const [search, setSearch] = useState('');
  const [person, setPerson] = useState<Choice | null>(null);
  const [page, setPage] = useState(1);
  const words = useDelayed(search);
  const list = useApi<AccessLog>(`/documents/log?page=${page}&search=${encodeURIComponent(words)}${person ? `&employmentId=${person.id}` : ''}`);
  return (
    <Card title={t('doc.tab.log')}>
      <p className="hint">{t('doc.logNote')}</p>
      <div className="filters">
        <Field label={t('doc.searchLog')}><input type="search" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} /></Field>
        <PersonPicker label={t('doc.papersOf')} value={person} onChange={(p) => { setPerson(p); setPage(1); }} />
        {person && <button onClick={() => { setPerson(null); setPage(1); }}>{t('all')}</button>}
      </div>
      <Loaded query={list}>{(l) => l.items.length === 0 ? <p className="empty">{t('doc.logEmpty')}</p> : (
        <>
          <div className="scroll"><table><thead><tr><th>{t('doc.when')}</th><th>{t('doc.who')}</th><th>{t('doc.what')}</th><th>{t('doc.owner')}</th></tr></thead>
            <tbody>{l.items.map((a) => <tr key={a.id}><td className="nowrap">{time(a.at)}</td><td>{a.userName}</td><td><b>{a.name}</b><br /><small>{t(`doc.log.${a.kind}`)}</small></td><td>{a.owner ?? '–'}</td></tr>)}</tbody></table></div>
          <Pager total={l.total} size={l.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
    </Card>
  );
}

const wishes = ['Copy', 'Correct', 'Delete', 'Stop'] as const;

/** Who asked what is known about them, or wants it changed, and what they were told. */
function DataRequests({ isMine = false }: { isMine?: boolean }) {
  const { t, date } = useI18n();
  const [open, setOpen] = useState<DataRequest | 'new'>();
  const [person, setPerson] = useState<Choice | null>(null);
  const list = useApi<DataRequest[]>(`/documents/data-requests?all=${!isMine}`);
  const close = () => { setOpen(undefined); setPerson(null); };
  const add = useSave((form) => api.post('/documents/data-requests', { wish: form.get('wish'), text: form.get('text'), employmentId: person?.id ?? null, name: person || isMine ? null : form.get('name'), on: form.get('on') || null }), close);
  const answer = useSave((form) => api.post(`/documents/data-requests/${(open as DataRequest).id}/close`, { state: form.get('state'), answer: form.get('answer') }), close);
  const later = useSave((form) => api.put(`/documents/data-requests/${(open as DataRequest).id}/due`, { due: form.get('due') }));
  return (
    <Card title={t(isMine ? 'doc.tab.data' : 'doc.tab.requests')} actions={<>{!isMine && <button onClick={() => download('/documents/data-requests/register.xlsx', 'data-requests.xlsx')}>{t('excel')}</button>}<button className="primary" onClick={() => setOpen('new')}>{t(isMine ? 'data.ask' : 'data.add')}</button></>}>
      <p className="hint">{t(isMine ? 'data.myNote' : 'data.note')}</p>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('data.none')}</p> : (
        <div className="scroll"><table>
          <thead><tr>{!isMine && <th>{t('name')}</th>}<th>{t('data.wish')}</th><th>{t('data.came')}</th><th>{t('data.due')}</th><th>{t('state')}</th><th /></tr></thead>
          <tbody>{all.map((r) => (
            <tr key={r.id}>
              {!isMine && <td>{r.employmentId ? <Link to={`/employees/${r.employmentId}`}>{r.name}</Link> : r.name}</td>}<td><b>{t(`data.wish.${r.wish}`)}</b><br /><small className="long">{r.text}</small></td><td className="nowrap">{date(r.on)}</td>
              <td className="nowrap">{date(r.due)} {r.state === 'Open' && r.due < today() && <span className="status bad">{t('eng.late')}</span>}</td>
              <td><span className={`status ${r.state === 'Open' ? 'wait' : r.state === 'Done' ? 'good' : 'bad'}`}>{t(`data.state.${r.state}`)}</span>{r.answer && <><br /><small className="long">{r.answer}</small><br /><small>{r.closedBy}, {date(r.closedOn!)}</small></>}</td>
              <td className="row-actions">{r.canAnswer && <button className="link" onClick={() => setOpen(r)}>{t('data.answer')}</button>}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}</Loaded>
      {open === 'new' && (
        <FormDialog title={t(isMine ? 'data.ask' : 'data.add')} submit={t(isMine ? 'send' : 'save')} onClose={close} error={add.error} busy={add.isPending} onSubmit={(form) => add.mutate(form)}>
          <Field label={t('data.wish')}><select name="wish">{wishes.map((w) => <option key={w} value={w}>{t(`data.wish.${w}`)}</option>)}</select></Field>
          {!isMine && <><Field label={t('data.came')}><input name="on" type="date" max={today()} defaultValue={today()} /></Field><PersonPicker label={t('employee')} value={person} onChange={setPerson} />{!person && <Field label={t('data.outside')}><input name="name" required maxLength={200} /></Field>}</>}
          <div className="wide"><Field label={t('data.text')}><textarea name="text" required maxLength={4000} /></Field></div>
        </FormDialog>
      )}
      {open && open !== 'new' && (
        <FormDialog title={`${t(`data.wish.${open.wish}`)}: ${open.name}`} submit={t('data.close')} onClose={close} error={answer.error ?? later.error} busy={answer.isPending} onSubmit={(form) => answer.mutate(form)}>
          <p className="wide long">{open.text}</p>
          <Field label={t('state')}><select name="state">{(['Done', 'Refused'] as const).map((s) => <option key={s} value={s}>{t(`data.state.${s}`)}</option>)}</select></Field>
          <Field label={t('data.due')}><input name="due" type="date" min={open.on} defaultValue={open.due} onChange={(e) => { if (e.target.value) { const form = new FormData(); form.set('due', e.target.value); later.mutate(form); } }} /></Field>
          <div className="wide"><Field label={t('data.answer')}><textarea name="answer" required maxLength={4000} /></Field></div>
          <p className="wide hint">{t('data.answerNote')}</p>
        </FormDialog>
      )}
    </Card>
  );
}

/** How long records are kept, and for whom nothing may be deleted. Nothing is deleted without somebody pressing the button. */
function Keeping() {
  const { t, date, time } = useI18n();
  const message = useMessage();
  const [rule, setRule] = useState<Retention['kinds'][number]>();
  const [deleting, setDeleting] = useState<Retention['kinds'][number]>();
  const [holding, setHolding] = useState(false);
  const [person, setPerson] = useState<Choice | null>(null);
  const state = useApi<Retention>('/retention');
  const holds = useApi<LegalHold[]>('/retention/holds');
  const set = useSave((form) => api.put(`/retention/${rule!.kind}`, { months: form.get('months') ? Number(form.get('months')) : null }), () => setRule(undefined));
  const remove = useSend((k: Retention['kinds'][number]) => api.post<{ deleted: number }>(`/retention/${k.kind}/delete`, { expected: k.count }), (r) => { setDeleting(undefined); message(t('doc.deletedN', { n: r.deleted })); });
  const hold = useSave((form) => api.post('/retention/holds', { employmentId: person!.id, reason: form.get('reason') }), () => setHolding(false));
  const lift = useSend((id: string) => api.post(`/retention/holds/${id}/lift`, {}), () => message(t('saved')));
  return (
    <>
      <Card title={t('doc.tab.retention')}>
        <p className="hint">{t('doc.keepNote')}</p>
        <Loaded query={state}>{(s) => (
          <>
            <div className="scroll"><table><thead><tr><th>{t('doc.records')}</th><th>{t('doc.keptFor')}</th><th>{t('doc.mayGo')}</th><th /></tr></thead>
              <tbody>{s.kinds.map((k) => (
                <tr key={k.kind}><td><b>{t(`doc.keep.${k.kind}`)}</b><br /><small>{t(`doc.keepFrom.${k.kind}`)}</small></td><td>{k.months ? t('asset.monthsN', { n: k.months }) : t('doc.keptAlways')}</td><td>{k.before ? t('doc.countBefore', { n: k.count, date: date(k.before) }) : '–'}</td>
                  <td><button className="link" onClick={() => setRule(k)}>{t('edit')}</button>{s.canDelete && k.count > 0 && <button className="danger" onClick={() => setDeleting(k)}>{t('doc.delete')}</button>}</td></tr>
              ))}</tbody></table></div>
            {s.runs.length > 0 && <><h3 className="gap-above">{t('doc.deletedBefore')}</h3><ul className="requests">{s.runs.map((r) => <li key={r.id}><b>{t(`doc.keep.${r.kind}`)}</b><span>{t('doc.countBefore', { n: r.count, date: date(r.before) })}</span><small>{r.by}, {time(r.at)}</small></li>)}</ul></>}
          </>
        )}</Loaded>
      </Card>
      <Card title={t('doc.holds')} actions={<button className="primary" onClick={() => { setPerson(null); setHolding(true); }}>{t('doc.newHold')}</button>}>
        <p className="hint">{t('doc.holdsNote')}</p>
        <ErrorNote error={lift.error} />
        <Loaded query={holds}>{(all) => all.length === 0 ? <p className="empty">{t('doc.noHolds')}</p> : (
          <ul className="requests">{all.map((h) => <li key={h.id}><b>{h.name}</b><span>{h.reason}</span><small>{h.by}, {date(h.from)}</small>{h.liftedOn ? <span className="status">{t('doc.lifted', { date: date(h.liftedOn), name: h.liftedBy! })}</span> : <button disabled={lift.isPending} onClick={() => lift.mutate(h.id)}>{t('doc.lift')}</button>}</li>)}</ul>
        )}</Loaded>
      </Card>
      {rule && (
        <FormDialog title={t(`doc.keep.${rule.kind}`)} submit={t('save')} onClose={() => { setRule(undefined); set.reset(); }} error={set.error} busy={set.isPending} onSubmit={(form) => set.mutate(form)}>
          <Field label={t('doc.keepMonths')}><input name="months" type="number" min={6} max={1200} defaultValue={rule.months ?? ''} placeholder={t('doc.keptAlways')} /></Field>
          <p className="wide hint">{t('doc.keepLaw')}</p>
        </FormDialog>
      )}
      {deleting && (
        <FormDialog title={t('doc.deleteTitle')} submit={t('doc.deleteForGood', { n: deleting.count })} onClose={() => { setDeleting(undefined); remove.reset(); }} error={remove.error} busy={remove.isPending} onSubmit={() => remove.mutate(deleting)}>
          <p className="wide">{t(`doc.keep.${deleting.kind}`)}: {t('doc.countBefore', { n: deleting.count, date: date(deleting.before!) })}</p>
          <p className="wide notice">{t('doc.deleteNote')}</p>
          <div className="wide"><Check name="sure" required>{t('doc.sure')}</Check></div>
        </FormDialog>
      )}
      {holding && (
        <FormDialog title={t('doc.newHold')} submit={t('save')} onClose={() => { setHolding(false); hold.reset(); }} error={hold.error} busy={hold.isPending || !person} onSubmit={(form) => hold.mutate(form)}>
          <PersonPicker label={t('employee')} value={person} onChange={setPerson} />
          <div className="wide"><Field label={t('reason')}><input name="reason" required maxLength={1000} /></Field></div>
        </FormDialog>
      )}
    </>
  );
}
