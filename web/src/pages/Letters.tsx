import { useEffect, useState } from 'react';
import { Link, Route, Routes, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { api, useApi, type AudienceRule, type IssuedLetter, type LetterCheck, type LetterList, type LetterRow, type LetterState, type LetterTemplate, type LetterTemplates, type MyLetters, type SignatureState, type TrainingSetup } from '../api';
import { LanguageChoice } from '../App';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Page, Pager, useDelayed, useFreshNames, useMessage, useSave, useSend, type Choice } from '../ui';
import { SavedViews } from '../views';
import { AudienceForm, isSomebody, nobody } from './Audience';
import { Code } from './Certificate';
import { Letterhead } from './Company';
import { PeopleList } from './Engagement';

const tones: Record<LetterState, string> = { Asked: 'wait', Issued: 'good', Refused: 'bad', Cancelled: '', Revoked: 'bad' };
const signs: Record<SignatureState, string> = { NotNeeded: '', Waiting: 'wait', Signed: 'good', Declined: 'bad' };

function State({ letter: l }: { letter: { state: LetterState; signature: SignatureState } }) {
  const { t } = useI18n();
  return <><span className={`status ${tones[l.state]}`}>{t(`letter.state.${l.state}`)}</span>{l.state === 'Issued' && l.signature !== 'NotNeeded' && <> <span className={`status ${signs[l.signature]}`}>{t(`letter.sign.${l.signature}`)}</span></>}</>;
}

function LanguageField({ isBangla }: { isBangla: boolean }) {
  const { t } = useI18n();
  return <Field label={t('letter.language')}><select name="language" defaultValue={isBangla ? 'bn' : 'en'}><option value="en">English</option><option value="bn">বাংলা</option></select></Field>;
}

export function MyLetterList() {
  const { t, date, language } = useI18n();
  const message = useMessage();
  const [params, setParams] = useSearchParams();
  const [asking, setAsking] = useState(params.has('new'));
  const mine = useApi<MyLetters>('/letters/mine');
  const close = () => { setAsking(false); setParams({ tab: 'letters' }, { replace: true }); };
  const ask = useSend((form: FormData) => api.post('/letters', { templateId: form.get('templateId'), isBangla: form.get('language') === 'bn', purpose: form.get('purpose') || null }), () => { message(t('letter.asked')); close(); });
  const drop = useSend((id: string) => api.remove(`/letters/${id}`), () => message(t('saved')));
  return (
    <Card title={t('doc.tab.myLetters')} actions={mine.data?.canAsk && mine.data.templates.length > 0 && <button className="primary" onClick={() => setAsking(true)}>{t('letter.ask')}</button>}>
      <ErrorNote error={drop.error} />
      <Loaded query={mine}>{(m) => (
        <>
          {m.items.length === 0 ? <p className="empty">{t('letter.none')}</p> : (
            <ul className="requests">{m.items.map((l) => (
              <li key={l.id}>{l.number ? <Link to={`/letters/${l.id}`}>{l.title}</Link> : <b>{l.title}</b>}<span>{[l.number, l.purpose, l.answer].filter(Boolean).join(' · ')}</span><small>{date(l.issuedOn ?? l.askedOn)}</small><State letter={l} />
                {l.state === 'Asked' && <button className="link" disabled={drop.isPending} onClick={() => drop.mutate(l.id)}>{t('letter.cancel')}</button>}</li>
            ))}</ul>
          )}
          {asking && m.canAsk && (
            <FormDialog title={t('letter.ask')} submit={t('send')} onClose={close} error={ask.error} busy={ask.isPending} onSubmit={(form) => ask.mutate(form)}>
              <Field label={t('letter.which')}><select name="templateId" required defaultValue={m.templates.some((x) => x.id === params.get('template')) ? params.get('template')! : ''}><option value="" disabled>{t('choose')}</option>{m.templates.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
              <LanguageField isBangla={language === 'bn'} />
              <div className="wide"><Field label={t('letter.purpose')}><input name="purpose" maxLength={300} defaultValue={params.get('purpose') ?? ''} placeholder={t('letter.purposeExample')} /></Field></div>
            </FormDialog>
          )}
        </>
      )}</Loaded>
    </Card>
  );
}

export function LetterDesk() {
  const { t, date } = useI18n();
  const [filter, setFilter] = useState({ state: 'Asked', signature: '', search: '' });
  const [page, setPage] = useState(1);
  const { state } = useLocation() as { state: { people?: Choice[] } | null };
  const [open, setOpen] = useState<LetterRow | 'send' | undefined>(state?.people ? 'send' : undefined);
  const search = useDelayed(filter.search);
  const query = new URLSearchParams(Object.entries({ ...filter, search }).filter(([, v]) => v));
  const list = useApi<LetterList>(`/letters?${query}&page=${page}`);
  const set = (part: Partial<typeof filter>) => { setFilter({ ...filter, ...part }); setPage(1); };
  return (
    <Card title={t('doc.tab.letters')} actions={<button className="primary" onClick={() => setOpen('send')}>{t('letter.send')}</button>}>
      <div className="filters">
        <Field label={t('letter.search')}><input type="search" value={filter.search} onChange={(e) => set({ search: e.target.value })} /></Field>
        <Field label={t('state')}><select value={filter.state} onChange={(e) => set({ state: e.target.value })}><option value="">{t('all')}</option>{(Object.keys(tones) as LetterState[]).map((s) => <option key={s} value={s}>{t(`letter.state.${s}`)}</option>)}</select></Field>
        <Field label={t('letter.signature')}><select value={filter.signature} onChange={(e) => set({ signature: e.target.value })}><option value="">{t('all')}</option>{(Object.keys(signs) as SignatureState[]).map((s) => <option key={s} value={s}>{t(`letter.sign.${s}`)}</option>)}</select></Field>
      </div>
      <SavedViews list="letters" now={filter.search || filter.signature || filter.state !== 'Asked' ? JSON.stringify(filter) : ''} onOpen={(filters) => set(JSON.parse(filters) as typeof filter)} />
      <Loaded query={list}>{(l) => (
        <>
          {l.waiting > 0 && <p className="hint">{t('letter.waitingN', { n: l.waiting })}</p>}
          {l.items.length === 0 ? <p className="empty">{t('letter.noneHere')}</p> : (
            <div className="scroll"><table><thead><tr><th>{t('employee')}</th><th>{t('letter.letter')}</th><th>{t('date')}</th><th>{t('state')}</th><th /></tr></thead>
              <tbody>{l.items.map((x) => (
                <tr key={x.id}><td><Link to={`/employees/${x.employmentId}`}>{x.name}</Link></td><td>{x.number ? <Link to={`/letters/${x.id}`}>{x.title}</Link> : <b>{x.title}</b>}<br /><small>{[x.number, x.purpose, t(x.isBangla ? 'letter.bangla' : 'letter.english')].filter(Boolean).join(' · ')}</small></td>
                  <td className="nowrap">{date(x.issuedOn ?? x.askedOn)}</td><td><State letter={x} />{x.answer && <><br /><small>{x.answer}</small></>}</td><td>{x.state === 'Asked' && <button className="primary" onClick={() => setOpen(x)}>{t('letter.write')}</button>}</td></tr>
              ))}</tbody></table></div>
          )}
          <Pager total={l.total} size={l.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {open === 'send' && <SendDialog start={state?.people} onClose={() => setOpen(undefined)} />}
      {open && open !== 'send' && <IssueDialog letter={open} onClose={() => setOpen(undefined)} />}
    </Card>
  );
}

/** The letter as it will be, to read and correct before it gets its number. */
function IssueDialog({ letter, onClose }: { letter: LetterRow; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const [refusing, setRefusing] = useState(false);
  const [isSent, setIsSent] = useState(false);
  const draft = useApi<{ text: string }>(`/letters/${letter.id}/draft`, !isSent); // afterwards there is no draft any more
  const send = useSend(async (form: FormData) => { setIsSent(true); await (refusing ? api.post(`/letters/${letter.id}/refuse`, { why: form.get('why') }) : api.post(`/letters/${letter.id}/issue`, { text: form.get('text') })); }, () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={`${letter.title}: ${letter.name}`} submit={t(refusing ? 'letter.refuse' : 'letter.issue')} onClose={onClose} error={send.error ?? draft.error} busy={send.isPending || (!refusing && !draft.data)} onSubmit={(form) => send.mutate(form)}>
      {letter.purpose && <p className="wide">{t('letter.purpose')}: {letter.purpose}</p>}
      {letter.hasSalary && <p className="wide notice">{t('letter.showsSalary')}</p>}
      {refusing ? <div className="wide"><Field label={t('reason')}><input name="why" required maxLength={500} autoFocus /></Field></div>
        : draft.data && <div className="wide"><Field label={t('letter.text')}><textarea name="text" className="tall" lang={letter.isBangla ? 'bn' : 'en'} required maxLength={20000} defaultValue={draft.data.text} /></Field><p className="hint">{t('letter.issueNote')}</p></div>}
      <div className="wide"><button type="button" className="link" onClick={() => setRefusing(!refusing)}>{t(refusing ? 'letter.writeAfterAll' : 'letter.refuseInstead')}</button></div>
    </FormDialog>
  );
}

function SendDialog({ start = [], onClose }: { start?: Choice[]; onClose: () => void }) {
  const { t, language } = useI18n();
  const message = useMessage();
  const [people, setPeople] = useState<Choice[]>(start);
  const [isGroup, setIsGroup] = useState(false);
  const [audience, setAudience] = useState<AudienceRule>(nobody);
  const [sent, setSent] = useState<{ sent: number; ids: string[] }>();
  const setup = useApi<TrainingSetup>('/training/setup', isGroup);
  const templates = useApi<LetterTemplates>('/letters/templates');
  const send = useSend((form: FormData) => api.post<{ sent: number; ids: string[] }>('/letters/send', { templateId: form.get('templateId'), isBangla: form.get('language') === 'bn', purpose: form.get('purpose') || null, employmentIds: isGroup ? [] : people.map((p) => p.id), audience: isGroup ? audience : null }), (r) => { message(t('letter.sentN', { n: r.sent })); setSent(r); });
  if (sent) return (
    <FormDialog title={t('letter.sentN', { n: sent.sent })} onClose={onClose} onSubmit={() => {}} error={null} busy={false}>
      <p className="wide">{t('letter.sentNote')}</p>
      <p className="wide"><Link className="button" to="/letters/print" state={{ ids: sent.ids }}>{t('letter.printAll')}</Link></p>
    </FormDialog>
  );
  return (
    <FormDialog title={t('letter.send')} submit={t('letter.issue')} onClose={onClose} error={send.error ?? templates.error} busy={send.isPending || (isGroup ? !isSomebody(audience) : people.length === 0)} onSubmit={(form) => send.mutate(form)}>
      <Field label={t('letter.which')}><select name="templateId" required defaultValue=""><option value="" disabled>{t('choose')}</option>{templates.data?.items.filter((x) => !x.data.isRetired).map((x) => <option key={x.id} value={x.id}>{(language === 'bn' && x.data.nameBn) || x.data.name}</option>)}</select></Field>
      <LanguageField isBangla={language === 'bn'} />
      <label className="wide check"><input type="checkbox" checked={isGroup} onChange={(e) => setIsGroup(e.target.checked)} />{t('letter.toGroup')}</label>
      {isGroup ? <fieldset className="wide"><legend>{t('letter.toWhom')}</legend><ErrorNote error={setup.error} />{setup.data && <AudienceForm value={audience} onChange={setAudience} setup={setup.data} />}</fieldset>
        : <div className="wide"><PeopleList label={t('letter.toWhom')} value={people} onChange={setPeople} /></div>}
      <div className="wide"><Field label={t('letter.purpose')}><input name="purpose" maxLength={300} /></Field></div>
      <p className="wide hint">{t('letter.sendNote')}</p>
    </FormDialog>
  );
}

export function Templates() {
  const { t } = useI18n();
  const [editing, setEditing] = useState<LetterTemplates['items'][number] | 'new'>();
  const list = useApi<LetterTemplates>('/letters/templates');
  const d: Partial<LetterTemplate> = editing && editing !== 'new' ? editing.data : {};
  const save = useSave((form) => {
    const text = (key: string) => form.get(key) || null;
    const body = { name: text('name'), nameBn: text('nameBn'), text: text('text'), textBn: text('textBn'), canBeAsked: form.has('canBeAsked'), needsSignature: form.has('needsSignature'), signer: text('signer'), signerTitle: text('signerTitle'), isRetired: form.has('isRetired') };
    return editing === 'new' ? api.post('/letters/templates', body) : api.put(`/letters/templates/${editing!.id}`, body);
  }, () => setEditing(undefined));
  return (
    <Card title={t('doc.tab.templates')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('letter.newTemplate')}</button>}>
      <p className="hint">{t('letter.templatesNote')}</p>
      <Loaded query={list}>{(l) => (
        <ul className="requests">{l.items.map((x) => (
          <li key={x.id}><button className="link" onClick={() => setEditing(x)}>{x.data.name}</button><span lang="bn">{x.data.nameBn}</span>{x.data.canBeAsked && <span className="status info">{t('letter.byAsking')}</span>}{x.data.needsSignature && <span className="status wait">{t('letter.signedBack')}</span>}{x.hasSalary && <span className="status">{t('letter.withSalary')}</span>}{x.data.isRetired && <span className="status">{t('notUsed')}</span>}</li>
        ))}</ul>
      )}</Loaded>
      {editing && (
        <FormDialog title={d.name ?? t('letter.newTemplate')} submit={t('save')} onClose={() => { setEditing(undefined); save.reset(); }} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Field label={t('nameEn')}><input name="name" required maxLength={150} defaultValue={d.name} /></Field><Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={150} defaultValue={d.nameBn ?? ''} /></Field>
          <p className="wide hint">{t('letter.places')} <bdi>{list.data?.places.map((p) => `{${p}}`).join(' ')}</bdi></p>
          <div className="wide"><Field label={t('letterEn')}><textarea name="text" className="tall" required maxLength={20000} defaultValue={d.text} /></Field></div>
          <div className="wide"><Field label={t('letterBn')}><textarea name="textBn" className="tall" lang="bn" maxLength={20000} defaultValue={d.textBn ?? ''} /></Field></div>
          <Field label={t('letter.signer')}><input name="signer" maxLength={200} defaultValue={d.signer ?? ''} /></Field><Field label={t('letter.signerTitle')}><input name="signerTitle" maxLength={200} defaultValue={d.signerTitle ?? ''} /></Field>
          <div className="wide"><Check name="canBeAsked" on={d.canBeAsked}>{t('letter.canBeAsked')}</Check><Check name="needsSignature" on={d.needsSignature}>{t('letter.needsSignature')}</Check>{editing !== 'new' && <Check name="isRetired" on={d.isRetired}>{t('notUsed')}</Check>}</div>
        </FormDialog>
      )}
    </Card>
  );
}

/** The letter as it is printed. */
function LetterPaper({ letter: l }: { letter: IssuedLetter }) {
  const { t, date, time } = useI18n();
  const address = `${location.origin}/verify-letter/${l.companyCode}/${l.code}`;
  return (
    <article className="letter paper" lang={l.isBangla ? 'bn' : 'en'}>
      <header><Letterhead name={l.company} bangla={l.isBangla} /><span>{l.number}<br />{date(l.issuedOn)}</span></header>
      <div className="text">{l.text}</div>
      <footer>
        <div>{l.signer && <><b>{l.signer}</b><br />{l.signerTitle}</>}</div>
        {l.signature === 'Signed' && <div><b>{l.signedBy}</b><br />{t('letter.signedAt', { at: time(l.signedAt!) })}{l.seal && <><br /><small>{t('letter.seal')} {l.seal.slice(0, 16)}</small></>}</div>}
        <figure><Code text={address} /><figcaption>{l.code.match(/.{1,4}/g)!.join('-')}</figcaption></figure>
      </footer>
      {l.state !== 'Issued' && <p className="stamp">{t(`letter.state.${l.state}`)}</p>}
    </article>
  );
}

/** All letters of one sending, one after the other, for the printer. */
export function LettersPrintPage() {
  const { t, n } = useI18n();
  const sent = (useLocation().state as { ids?: string[] } | null)?.ids ?? [];
  const [letters, setLetters] = useState<IssuedLetter[]>([]);
  const load = useSend(async () => { for (const id of sent) { const one = await api.get<IssuedLetter>(`/letters/${id}`); setLetters((all) => [...all, one]); } });
  return (
    <Page title={t('letter.printAll')} note={t('letter.printAllNote', { n: n(sent.length) })} actions={letters.length < sent.length
      ? <button className="primary" disabled={load.isPending} onClick={() => { setLetters([]); load.mutate(undefined); }}>{load.isPending ? `${n(letters.length)} / ${n(sent.length)}` : t('letter.getAll')}</button>
      : sent.length > 0 && <button className="primary" onClick={() => window.print()}>{t('print')}</button>}>
      <ErrorNote error={load.error} />
      {sent.length === 0 && <Card><p className="empty">{t('letter.nothingToPrint')}</p></Card>}
      {letters.map((l) => <LetterPaper key={l.id} letter={l} />)}
    </Page>
  );
}

/** The issued letter on paper size. It keeps the language it was written in. */
export function LetterPage() {
  const { id } = useParams();
  const { t } = useI18n();
  const [open, setOpen] = useState<'sign' | 'decline' | 'revoke'>();
  const letter = useApi<IssuedLetter>(`/letters/${id}`);
  const save = useSave((form) => api.post(`/letters/${id}/${open}`, open === 'sign' ? { password: form.get('password') } : { why: form.get('why') }), () => setOpen(undefined));
  return (
    <Loaded query={letter}>{(l) => {
      const address = `${location.origin}/verify-letter/${l.companyCode}/${l.code}`;
      const mustSign = l.isMine && l.state === 'Issued' && l.signature === 'Waiting';
      return (
        <Page title={l.title} note={<>{l.number} · {l.name} <State letter={l} /></>} actions={<>
          {l.canRevoke && l.state === 'Issued' && <button className="danger" onClick={() => setOpen('revoke')}>{t('letter.revoke')}</button>}
          {mustSign && <><button onClick={() => setOpen('decline')}>{t('letter.decline')}</button><button className="primary" onClick={() => setOpen('sign')}>{t('letter.signIt')}</button></>}
          {l.state === 'Issued' && !mustSign && <button className="primary" onClick={() => window.print()}>{t('print')}</button>}
        </>}>
          {mustSign && <p className="notice">{t('letter.readThenSign')}</p>}
          {l.answer && <p className="notice">{t('reason')}: {l.answer}</p>}
          {l.declinedWhy && <p className="notice">{t('letter.declinedWhy')}: {l.declinedWhy}</p>}
          {!l.isSealIntact && <p className="card error" role="alert">{t('letter.sealBroken')}</p>}
          <LetterPaper letter={l} />
          <p className="hint">{t('letter.address')} <a href={address}>{address}</a></p>
          {open && (
            <FormDialog title={t(open === 'sign' ? 'letter.signIt' : open === 'decline' ? 'letter.decline' : 'letter.revoke')} submit={t(open === 'sign' ? 'letter.signIt' : open === 'decline' ? 'letter.decline' : 'letter.revoke')} onClose={() => { setOpen(undefined); save.reset(); }} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
              {open === 'sign' ? <><p className="wide">{t('letter.signNote')}</p><Check name="read" required>{t('letter.haveRead')}</Check><Field label={t('password')}><input name="password" type="password" autoComplete="current-password" required /></Field></>
                : <><p className="wide">{t(open === 'decline' ? 'letter.declineNote' : 'letter.revokeNote')}</p><div className="wide"><Field label={t('reason')}><input name="why" required maxLength={500} /></Field></div></>}
            </FormDialog>
          )}
        </Page>
      );
    }}</Loaded>
  );
}

/** Open to anybody who holds a letter: did the company write it, and does it still count? */
export function VerifyLetter() {
  useFreshNames();
  return <Routes><Route path="/:company/:code?" element={<VerifyPage />} /><Route path="*" element={<VerifyPage />} /></Routes>;
}

function VerifyPage() {
  const { company = '', code } = useParams();
  const { t, date } = useI18n();
  const navigate = useNavigate();
  const check = useApi<LetterCheck>(`/public-letters/${encodeURIComponent(company)}/${encodeURIComponent(code ?? '')}`, !!company && !!code);
  useEffect(() => { document.title = t('letter.verify'); }, [t]);
  const missing = check.error && 'status' in check.error && check.error.status === 404;
  return (
    <div className="careers">
      <header><b>{t('letter.verify')}</b><LanguageChoice /></header>
      <main>
        {code && (missing ? <p className="card error" role="alert">{t('letter.unknown')}</p> : (
          <Loaded query={check}>{(c) => (
            <section className="card">
              <h2>{t(c.state === 'Issued' ? 'letter.isReal' : 'letter.isRevoked', { company: c.company })}</h2>
              <Facts items={[[t('letter.letter'), <b>{c.title}</b>], [t('letter.about'), c.name], [t('letter.number'), c.number], [t('date'), date(c.issuedOn)], [t('letter.signature'), c.isSigned && t('letter.sign.Signed')]]} />
              <p className="hint">{t('letter.compare')}</p>
            </section>
          )}</Loaded>
        ))}
        {company ? (
          <form className="card" onSubmit={(e) => { e.preventDefault(); navigate(`/verify-letter/${company}/${encodeURIComponent(String(new FormData(e.currentTarget).get('code')).trim().toUpperCase())}`); }}>
            <h2>{t(code ? 'letter.another' : 'letter.enterCode')}</h2>
            <div className="form"><Field label={t('letter.code')}><input name="code" required placeholder="XXXX-XXXX-XXXX" maxLength={20} /></Field></div>
            <div className="actions end"><button className="primary">{t('lms.verify.check')}</button></div>
          </form>
        ) : <p className="card empty">{t('pageMissing')} <Link to="/">{t('home')}</Link></p>}
      </main>
    </div>
  );
}
