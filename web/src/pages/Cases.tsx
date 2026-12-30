import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, download, useApi, type CaseDetail, type CaseList, type CaseRow, type CaseState, type Finding, type Severity } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Page, today, useMessage, useSave, useSend, type Choice } from '../ui';
import { PeopleList } from './Engagement';

const tones: Record<CaseState, string> = { Received: 'wait', Investigating: 'info', Resolved: 'good', Closed: '', Withdrawn: '' };
const severities: Severity[] = ['Normal', 'High', 'Urgent'];
const findings: Finding[] = ['Upheld', 'PartlyUpheld', 'NotUpheld', 'NotProven', 'Settled'];

function State({ value }: { value: CaseState }) {
  const { t } = useI18n();
  return <span className={`status ${tones[value]}`}>{t(`eng.case.${value}`)}</span>;
}

export function Cases({ canRaise }: { canRaise: boolean }) {
  const { t } = useI18n();
  const message = useMessage();
  const [raising, setRaising] = useState(false);
  const [anonymous, setAnonymous] = useState(false);
  const [about, setAbout] = useState<Choice[]>([]);
  const [raised, setRaised] = useState<{ number: string; key: string }>();
  const [followed, setFollowed] = useState<{ key: string; case: CaseDetail }>();
  const [showOver, setShowOver] = useState(false);
  const list = useApi<CaseList>('/engagement/cases');
  const raise = useSend((form: FormData) => api.post<{ number: string; key: string | null }>('/engagement/cases', { kindCode: form.get('kind'), severity: form.get('severity'), subject: form.get('subject'), text: form.get('text'), about: about.map((p) => p.id), isAnonymous: anonymous }),
    ({ number, key }) => { setRaising(false); setAbout([]); if (key) setRaised({ number, key }); else message(t('eng.caseSent', { number })); });
  const follow = useSend(async (key: string) => ({ key, case: await api.post<CaseDetail>('/engagement/cases/by-key', { key }) }), setFollowed);
  if (followed) return <><p className="bar-above"><button onClick={() => setFollowed(undefined)}>{t('eng.leaveCase')}</button></p><h2 className="bar-above">{followed.case.number}</h2><CaseView c={followed.case} caseKey={followed.key} onChange={() => follow.mutate(followed.key)} /></>;
  return (
    <Loaded query={list}>{(l) => {
      const shown = l.toHandle.filter((c) => showOver || (c.state !== 'Closed' && c.state !== 'Withdrawn'));
      return (
        <>
          {canRaise && (
            <Card title={t('eng.myCases')} actions={<button className="primary" onClick={() => setRaising(true)}>{t('eng.raise')}</button>}>
              <p className="hint">{t('eng.caseNote', { n: l.caseDays })}</p>
              {l.mine.length > 0 && <Rows list={l.mine} />}
              {l.anonymousCases && (
                <form className="filters" onSubmit={(e) => { e.preventDefault(); follow.mutate(String(new FormData(e.currentTarget).get('key'))); }}>
                  <Field label={t('eng.haveKey')}><input name="key" required autoComplete="off" spellCheck={false} /></Field><button className="fit" disabled={follow.isPending}>{t('eng.openWithKey')}</button>
                </form>
              )}
              <ErrorNote error={follow.error} />
            </Card>
          )}
          {l.mayHandle && (
            <Card title={t('eng.toHandle')} actions={<label className="check"><input type="checkbox" checked={showOver} onChange={(e) => setShowOver(e.target.checked)} />{t('eng.withClosed')}</label>}>
              {shown.length === 0 ? <p className="empty">{t('eng.noCases')}</p> : <Rows list={shown} asHandler />}
            </Card>
          )}
          {!canRaise && !l.mayHandle && <p className="card empty">{t('eng.noCases')}</p>}
          {raising && (
            <FormDialog title={t('eng.raise')} submit={t('send')} onClose={() => { setRaising(false); raise.reset(); }} error={raise.error} busy={raise.isPending} onSubmit={(form) => raise.mutate(form)}>
              <Field label={t('eng.caseKind')}><select name="kind" required defaultValue=""><option value="" disabled>{t('choose')}</option>{l.kinds.map((k) => <option key={k.code} value={k.code}>{k.name}</option>)}</select></Field>
              <Field label={t('eng.severity')}><select name="severity">{severities.map((s) => <option key={s} value={s}>{t(`eng.severity.${s}`)}</option>)}</select></Field>
              <div className="wide"><Field label={t('eng.shortTitle')}><input name="subject" required maxLength={200} /></Field></div>
              <div className="wide"><Field label={t('eng.whatHappened')}><textarea name="text" className="big" required maxLength={8000} /></Field></div>
              <div className="wide"><PeopleList label={t('eng.about')} value={about} onChange={setAbout} /><p className="hint">{t('eng.aboutNote')}</p></div>
              {l.anonymousCases && <div className="wide"><label className="check"><input type="checkbox" checked={anonymous} onChange={(e) => setAnonymous(e.target.checked)} />{t('eng.raiseWithoutName')}</label>{anonymous && <p className="notice">{t('eng.raiseWithoutNameNote')}</p>}</div>}
            </FormDialog>
          )}
          {raised && (
            <FormDialog title={t('eng.keepKey')} onClose={() => setRaised(undefined)} error={null} busy={false} onSubmit={() => {}}>
              <p className="wide">{t('eng.keepKeyNote', { number: raised.number })}</p>
              <p className="wide code">{raised.key.match(/.{4}/g)!.join('-')}</p>
            </FormDialog>
          )}
        </>
      );
    }}</Loaded>
  );
}

function Rows({ list, asHandler = false }: { list: CaseRow[]; asHandler?: boolean }) {
  const { t, date } = useI18n();
  return (
    <ul className="requests bar-above">
      {list.map((c) => (
        <li key={c.id}>
          <Link to={`/engagement/cases/${c.id}`}>{c.number}</Link><b>{c.subject}</b>
          <span>{c.kind} · {date(c.on)}{asHandler && ` · ${c.raisedBy ?? t('eng.withoutName')}`}{c.handlerName && ` · ${t('eng.with', { name: c.handlerName })}`}</span>
          <State value={c.state} />{c.severity !== 'Normal' && <span className="status bad">{t(`eng.severity.${c.severity}`)}</span>}{c.isLate && <span className="status bad">{t('lms.lateSince', { date: date(c.dueOn) })}</span>}
        </li>
      ))}
    </ul>
  );
}

export function CasePage() {
  const { id } = useParams();
  const { t } = useI18n();
  const detail = useApi<CaseDetail>(`/engagement/cases/${id}`);
  return <Loaded query={detail}>{(c) => <Page title={`${c.number}: ${c.subject}`} note={c.kind} actions={<Link to="/engagement?tab=cases">{t('eng.toCases')}</Link>}><CaseView c={c} /></Page>}</Loaded>;
}

/** One case, for those who look into it or for whoever raised it. */
function CaseView({ c, caseKey, onChange }: { c: CaseDetail; caseKey?: string; onChange?: () => void }) {
  const { t, date, time, label } = useI18n();
  const [open, setOpen] = useState<'resolve' | 'reopen' | 'withdraw' | 'plan'>();
  const key = caseKey ?? null;
  const path = `/engagement/cases/${c.id}`;
  const done = () => { setOpen(undefined); onChange?.(); };
  const isOver = c.state === 'Closed' || c.state === 'Withdrawn';
  const write = useSend(({ form }: { form: HTMLFormElement }) => { const f = new FormData(form); return api.post(`${path}/messages`, { text: f.get('text'), isNote: f.has('isNote'), key }); }, (_, { form }) => { form.reset(); onChange?.(); });
  const attach = useSend((file: File) => {
    const form = new FormData();
    form.append('file', file);
    if (key) form.append('key', key);
    return api.post(`${path}/files`, form);
  }, onChange);
  const decide = useSave((form) => api.post(`${path}/decide`, { to: open === 'reopen' ? 'Investigating' : 'Withdrawn', why: form.get('why') || null, key }), done);
  const accept = useSend(() => api.post(`${path}/decide`, { to: 'Closed', key }), done);
  const work = useSave((form) => api.put(path, Object.fromEntries([...form].map(([k, v]) => [k, v || null]))), done);
  const begin = useSend(() => api.put(path, { state: 'Investigating' }), done);
  const step = (text: string) => (text.startsWith('Given:') ? t('eng.step.Given', { name: text.slice(6) }) : label(`eng.step.${text}`, text));
  return (
    <>
      <Card>
        <Facts items={[
          [t('state'), <State value={c.state} />], [t('eng.severity'), t(`eng.severity.${c.severity}`)], [t('eng.raisedBy'), c.isAnonymous ? t('eng.withoutName') : c.raisedBy], [t('eng.raisedOn'), date(c.on)],
          [t('eng.answerDue'), <>{date(c.dueOn)} {c.isLate && <span className="status bad">{t('eng.late')}</span>}</>], [t('eng.handler'), c.handlerName], [t('eng.about'), c.about.join(', ')],
        ]} />
        <p className="long given-text gap-above">{c.text}</p>
        {c.outcome && <div className="gap-above"><h3>{t('eng.outcome')}: {t(`eng.finding.${c.finding!}`)}</h3><p className="long">{c.outcome}</p></div>}
        <ErrorNote error={accept.error ?? begin.error} />
        <div className="actions end">
          {c.isRaiser && c.state === 'Resolved' && <>{c.canReopen && <button onClick={() => setOpen('reopen')}>{t('eng.notSettled')}</button>}<button className="primary" disabled={accept.isPending} onClick={() => accept.mutate(undefined)}>{t('eng.accept')}</button></>}
          {c.isRaiser && !isOver && c.state !== 'Resolved' && <button onClick={() => setOpen('withdraw')}>{t('eng.withdraw')}</button>}
          {!c.isRaiser && !isOver && c.state !== 'Resolved' && <><button onClick={() => setOpen('plan')}>{t('eng.plan')}</button>{c.state === 'Received' ? <button className="primary" disabled={begin.isPending} onClick={() => begin.mutate(undefined)}>{t('eng.beginCase')}</button> : <button className="primary" onClick={() => setOpen('resolve')}>{t('eng.resolve')}</button>}</>}
        </div>
        {c.isRaiser && c.canReopen && <p className="hint">{t('eng.reopenUntil', { date: date(c.reopenUntil!) })}</p>}
      </Card>
      <Card title={t('eng.course')}>
        {c.entries.length === 0 ? <p className="empty">{t('eng.nothingYet')}</p> : (
          <ul className="feed">
            {c.entries.map((e) => e.kind === 'Step' || e.kind === 'Opened' ? (
              <li key={e.order} className="quiet"><small>{e.kind === 'Opened' ? t('eng.openedBy', { name: e.byName }) : step(e.text)} · {e.hasHour ? time(e.at) : date(e.at.slice(0, 10))}</small></li>
            ) : (
              <li key={e.order}>
                <small>{e.isFromRaiser ? c.isRaiser ? t('eng.you') : c.raisedBy ?? t('eng.withoutName') : e.byName} · {e.hasHour ? time(e.at) : date(e.at.slice(0, 10))} {e.kind === 'Note' && <span className="status wait">{t('eng.onlyHandlers')}</span>}</small>
                {e.text && <p className="long">{e.text}</p>}
                {e.fileId && <p><button className="link" onClick={() => download(`${path}/files/${e.fileId}`, e.fileName!, { key })}>{e.fileName}</button></p>}
              </li>
            ))}
          </ul>
        )}
        {!isOver && (
          <form className="gap-above" onSubmit={(e) => { e.preventDefault(); write.mutate({ form: e.currentTarget }); }}>
            <Field label={t(c.isRaiser ? 'eng.writeToHandlers' : 'eng.writeToRaiser')}><textarea name="text" required maxLength={8000} /></Field>
            {!c.isRaiser && <Check name="isNote">{t('eng.asNote')}</Check>}
            <ErrorNote error={write.error ?? attach.error} />
            <div className="actions end">
              <label className="button">{t(attach.isPending ? 'eng.sending' : 'eng.attach')}<input type="file" hidden accept=".pdf,.docx,.txt,.jpg,.jpeg,.png" disabled={attach.isPending} onChange={(e) => { if (e.target.files?.[0]) attach.mutate(e.target.files[0]); e.target.value = ''; }} /></label>
              <button className="primary" disabled={write.isPending}>{t('send')}</button>
            </div>
          </form>
        )}
      </Card>
      {(open === 'reopen' || open === 'withdraw') && (
        <FormDialog title={t(open === 'reopen' ? 'eng.notSettled' : 'eng.withdraw')} submit={t(open === 'reopen' ? 'send' : 'eng.withdraw')} onClose={() => setOpen(undefined)} error={decide.error} busy={decide.isPending} onSubmit={(form) => decide.mutate(form)}>
          {open === 'reopen' ? <div className="wide"><Field label={t('eng.whyNotSettled')}><textarea name="why" required maxLength={8000} /></Field></div> : <p className="wide">{t('eng.withdrawNote')}</p>}
        </FormDialog>
      )}
      {open === 'plan' && (
        <FormDialog title={t('eng.plan')} submit={t('save')} onClose={() => setOpen(undefined)} error={work.error} busy={work.isPending} onSubmit={(form) => work.mutate(form)}>
          <Field label={t('eng.handler')}><select name="handlerUserId" defaultValue={c.handlerUserId ?? ''}><option value="" disabled={!!c.handlerUserId}>{t('choose')}</option>{c.handlers.map((h) => <option key={h.userId} value={h.userId}>{h.name}</option>)}</select></Field>
          <Field label={t('eng.answerDue')}><input name="dueOn" type="date" required min={c.isLate ? c.dueOn : today()} defaultValue={c.dueOn} /></Field>
          <Field label={t('eng.caseKind')}><select name="kindCode" defaultValue={c.kindCode}>{c.kinds.map((k) => <option key={k.code} value={k.code}>{k.name}</option>)}</select></Field>
          <Field label={t('eng.severity')}><select name="severity" defaultValue={c.severity}>{severities.map((s) => <option key={s} value={s}>{t(`eng.severity.${s}`)}</option>)}</select></Field>
        </FormDialog>
      )}
      {open === 'resolve' && (
        <FormDialog title={t('eng.resolve')} submit={t('eng.sendOutcome')} onClose={() => setOpen(undefined)} error={work.error} busy={work.isPending} onSubmit={(form) => { form.set('state', 'Resolved'); work.mutate(form); }}>
          <Field label={t('eng.found')}><select name="finding" required defaultValue=""><option value="" disabled>{t('choose')}</option>{findings.map((f) => <option key={f} value={f}>{t(`eng.finding.${f}`)}</option>)}</select></Field>
          <div className="wide"><Field label={t('eng.outcomeForPerson')}><textarea name="outcome" className="big" required maxLength={4000} /></Field><p className="hint">{t('eng.outcomeNote')}</p></div>
        </FormDialog>
      )}
    </>
  );
}
