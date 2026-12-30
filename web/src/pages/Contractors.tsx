import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, download, useApi, type ContractorDetail, type ContractorPerson, type ContractorRow } from '../api';
import { useI18n } from '../i18n';
import { ImportExcel } from '../importing';
import { MoreInputs, readMore, useMoreFacts } from '../more';
import { Attach, Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Page, PersonPicker, today, useSave, useSend, type Choice } from '../ui';

/** A day on which a paper ends, with a mark when that is over or near. */
function Ends({ day }: { day: string | null }) {
  const { date } = useI18n();
  const soon = new Date(Date.now() + 30 * 86400_000).toISOString().slice(0, 10);
  return day ? <span className={day < today() ? 'status bad' : day <= soon ? 'status wait' : undefined}>{date(day)}</span> : <>–</>;
}

export function Contractors() {
  const { t, n } = useI18n();
  const [adding, setAdding] = useState(false);
  const list = useApi<ContractorRow[]>('/compliance/contractors');
  return (
    <Card title={t('comp.tab.contractors')} actions={<><button onClick={() => download('/compliance/contractors/people.xlsx', 'contractor-people.xlsx')}>{t('excel')}</button><button className="primary" onClick={() => setAdding(true)}>{t('firm.new')}</button></>}>
      <p className="hint">{t('firm.note')}</p>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('firm.none')}</p> : (
        <div className="scroll"><table>
          <thead><tr><th>{t('firm.firm')}</th><th>{t('firmMore.licenceUntil')}</th><th>{t('firmMore.insuredUntil')}</th><th>{t('firmMore.until')}</th><th className="num">{t('firm.people')}</th><th>{t('firm.papers')}</th></tr></thead>
          <tbody>{all.map((f) => (
            <tr key={f.id}><td><Link to={`/compliance/contractors/${f.id}`}>{f.data.name}</Link> {f.data.isRetired && <span className="status">{t('notUsed')}</span>}<br /><small>{f.data.work}</small></td>
              <td className="nowrap"><Ends day={f.data.licenceUntil} /></td><td className="nowrap"><Ends day={f.data.insuredUntil} /></td><td className="nowrap"><Ends day={f.data.until} /></td><td className="num">{n(f.people)}</td>
              <td>{f.withGaps > 0 ? <span className="status bad">{t('firm.withGaps', { n: f.withGaps })}</span> : f.people > 0 ? <span className="status good">{t('firm.complete')}</span> : '–'}</td></tr>
          ))}</tbody>
        </table></div>
      )}</Loaded>
      {adding && <FirmDialog onClose={() => setAdding(false)} />}
    </Card>
  );
}

function FirmDialog({ firm, onClose }: { firm?: ContractorDetail; onClose: () => void }) {
  const { t } = useI18n();
  const [owner, setOwner] = useState<Choice | null>(firm?.owner && firm.data.ownerId ? { id: firm.data.ownerId, name: firm.owner } : null);
  const save = useSave((form) => {
    const body = { name: form.get('name'), ...readMore('firmMore', form), ownerId: owner?.id ?? null, isRetired: form.has('isRetired') };
    return firm ? api.put(`/compliance/contractors/${firm.id}`, body) : api.post('/compliance/contractors', body);
  }, onClose);
  return (
    <FormDialog title={t(firm ? 'firm.firm' : 'firm.new')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('name')}><input name="name" required maxLength={200} defaultValue={firm?.data.name} /></Field>
      <PersonPicker label={t('comp.owner')} value={owner} onChange={setOwner} />
      <MoreInputs form="firmMore" start={firm?.data} />
      {firm && <div className="wide"><Check name="isRetired" on={firm.data.isRetired}>{t('notUsed')}</Check></div>}
    </FormDialog>
  );
}

export function ContractorPage() {
  const { id } = useParams();
  const { t } = useI18n();
  const more = useMoreFacts();
  const [open, setOpen] = useState<'edit' | 'import' | 'new' | ContractorPerson>();
  const path = `/compliance/contractors/${id}`;
  const firm = useApi<ContractorDetail>(path);
  return (
    <>
      <Link to="/compliance?tab=contractors">{t('goBack')}</Link>
      <Loaded query={firm}>{(f) => (
        <Page title={f.data.name} note={f.data.work ?? undefined} actions={<button onClick={() => setOpen('edit')}>{t('edit')}</button>}>
          <Card title={t('firm.firm')}>
            <Facts items={[...(f.owner ? [[t('comp.owner'), f.owner] as [string, string]] : []), ...more('firmMore', { ...f.data, work: null })]} />
            <h3>{t('firm.papers')}</h3>
            <Papers path={`${path}/files`} list={f.files} />
          </Card>
          <Card title={t('firm.people')} actions={<><button onClick={() => setOpen('import')}>{t('importExcel')}</button><button className="primary" onClick={() => setOpen('new')}>{t('firm.addPerson')}</button></>}>
            {f.people.length === 0 ? <p className="empty">{t('firm.nobody')}</p> : (
              <div className="scroll"><table>
                <thead><tr><th>{t('name')}</th><th>{t('workerMore.place')}</th><th>{t('workerMore.fitUntil')}</th><th>{t('firm.missing')}</th><th /></tr></thead>
                <tbody>{f.people.map((p) => (
                  <tr key={p.id}><td><b>{p.data.name}</b><br /><small>{[p.data.job, p.data.phone].filter(Boolean).join(' · ')}</small></td><td>{p.data.place ?? '–'}</td><td className="nowrap">{p.isGone ? '–' : <Ends day={p.data.fitUntil} />}</td>
                    <td>{p.isGone ? <span className="status">{t('firm.gone')}</span> : p.gaps.length === 0 ? <span className="status good">{t('firm.complete')}</span> : p.gaps.map((g) => <span key={g} className="status bad">{t(`firm.gap.${g}`)}</span>)}</td>
                    <td className="row-actions"><button className="link" onClick={() => setOpen(p)}>{t('open')}</button></td></tr>
                ))}</tbody>
              </table></div>
            )}
          </Card>
          {open === 'edit' && <FirmDialog firm={f} onClose={() => setOpen(undefined)} />}
          {open === 'import' && <ImportExcel path={`${path}/people`} note={t('firm.importNote')} onClose={() => setOpen(undefined)} />}
          {open && open !== 'edit' && open !== 'import' && <WorkerDialog path={`${path}/people`} person={open === 'new' ? undefined : f.people.find((p) => p.id === open.id) ?? open} onClose={() => setOpen(undefined)} />}
        </Page>
      )}</Loaded>
    </>
  );
}

function WorkerDialog({ path, person: p, onClose }: { path: string; person?: ContractorPerson; onClose: () => void }) {
  const { t } = useI18n();
  const save = useSave((form) => {
    const body = { name: form.get('name'), ...readMore('workerMore', form) };
    return p ? api.put(`${path}/${p.id}`, body) : api.post(path, body);
  }, onClose);
  const drop = useSend(() => api.remove(`${path}/${p!.id}`), onClose);
  return (
    <FormDialog title={p?.data.name ?? t('firm.addPerson')} submit={t('save')} onClose={onClose} error={save.error ?? drop.error} busy={save.isPending || drop.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('name')}><input name="name" required maxLength={200} defaultValue={p?.data.name} /></Field>
      <MoreInputs form="workerMore" start={p?.data} />
      {p && <div className="wide"><b>{t('firm.papers')}</b><Papers path={`${path}/${p.id}/files`} list={p.files} /><button type="button" className="link" disabled={drop.isPending} onClick={() => drop.mutate(undefined)}>{t('firm.removePerson')}</button></div>}
    </FormDialog>
  );
}

function Papers({ path, list }: { path: string; list: ContractorDetail['files'] }) {
  const { t } = useI18n();
  const drop = useSend((id: string) => api.remove(`${path}/${id}`));
  const add = useSend((file: File) => { const form = new FormData(); form.append('file', file); return api.post(path, form); });
  return (
    <>
      <ErrorNote error={drop.error ?? add.error} />
      {list.length > 0 && <ul className="requests">{list.map((f) => <li key={f.id}><button type="button" className="link" onClick={() => download(`${path}/${f.id}`, f.name)}>{f.name}</button><span>{f.addedBy}</span><button type="button" className="link" disabled={drop.isPending} onClick={() => drop.mutate(f.id)}>{t('remove')}</button></li>)}</ul>}
      <Attach text={t('firm.addPaper')} busy={add.isPending} onFile={(file) => add.mutate(file)} />
    </>
  );
}
