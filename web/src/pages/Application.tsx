import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { api, download, useApi, type Application, type Check, type EndCause, type InquiryKind, type InquiryRow, type InterviewRow, type Me, type Reason, type Requisition, type Stage, type Summary, type TestRow } from '../api';
import { PoolDialog } from './Pool';
import { useI18n } from '../i18n';
import { MoreInputs, readMore, useMoreFacts } from '../more';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, PersonPicker, Status, useMessage, useSend, type Choice } from '../ui';

type Open = { step: Extract<Stage, 'Rejected' | 'Withdrawn' | 'Screening'> | 'offer' | 'hire' | 'erase' } | 'times' | 'pool' | { interview?: InterviewRow } | { test?: TestRow } | { inquiry?: InquiryRow };

const causes: EndCause[] = ['MissingRequirement', 'TestResult', 'InterviewResult', 'CheckResult', 'BetterCandidate', 'Salary', 'JobClosed', 'NoAnswer', 'CandidateWithdrew', 'Other'];
const inquiryKinds: InquiryKind[] = ['Reference', 'Employment', 'Education', 'Background'];
const inquiryTones = { Open: 'wait', Clear: 'good', Concern: 'bad' };

export function ApplicationPage({ me }: { me: Me }) {
  const { id } = useParams();
  const application = useApi<Application>(`/recruitment/applications/${id}`);
  return <Loaded query={application}>{(a) => <Details key={a.id} me={me} application={a} />}</Loaded>;
}

function Details({ me, application: a }: { me: Me; application: Application }) {
  const { t, date, time, money } = useI18n();
  const message = useMessage();
  const [open, setOpen] = useState<Open>();
  const isHr = me.roles.includes('HrAdmin');
  const path = `/recruitment/applications/${a.id}`;
  const done = () => message(t('saved'));
  const move = useSend((to: Stage) => api.post(`${path}/stage`, { to, reason: null }), done);
  const answer = useSend((accepted: boolean) => api.post(`${path}/offer/answer`, { accepted }), done);
  const cv = useSend(() => download(`${path}/cv`, a.cv!));
  const { offer } = a;
  const more = useMoreFacts();
  const canOffer = (a.stage === 'Interview' && a.interviews.some((i) => i.isDone))
    || (a.stage === 'Offer' && !!offer && (offer.approval === 'Returned' || offer.approval === 'Rejected' || offer.state === 'Declined'));
  const isSelecting = a.stage === 'Screening' || a.stage === 'Interview' || a.stage === 'Offer';
  const close = () => setOpen(undefined);
  return (
    <>
      <Link to={`/recruitment/${a.requisition.id}`}>{a.requisition.position} · <bdi>{a.requisition.number}</bdi></Link>
      <Page title={a.fullName} note={<Status value={a.stage} />} actions={a.cv && <button onClick={() => cv.mutate(undefined)}>{t('openCv')}</button>}>
        <ErrorNote error={move.error ?? answer.error ?? cv.error} />
        <Card>
          <Facts items={[
            ...(isHr ? [[t('email'), a.email && <bdi>{a.email}</bdi>], [t('phone'), a.phone && <bdi>{a.phone}</bdi>]] as [string, React.ReactNode][] : []),
            [t('source'), <>{t(`channel.${a.channel}`)}{a.referredBy ? ` · ${a.referredBy}` : a.source && ` · ${a.source}`}</>], [t('keepUntil'), date(a.keepUntil)],
          ]} />
          {a.message && <><h3>{t('candidateMessage')}</h3><p className="long">{a.message}</p></>}
        </Card>
        {isHr && <CandidateMails path={path} canWrite={!!a.email} />}
        <Checks application={a} />
        {(isSelecting || a.tests.length > 0) && (
          <Card title={t('tests')} actions={isHr && isSelecting && <button onClick={() => setOpen({ test: undefined })}>{t('addTest')}</button>}>
            {a.tests.length === 0 ? <p className="hint">{t('noTests')}</p> : (
              <ul className="requests">
                {a.tests.map((x) => (
                  <li key={x.id}>
                    <b>{x.title}</b>
                    {x.dueOn && <span>{t('until', { date: date(x.dueOn) })}</span>}
                    {x.comment && <q>{x.comment}</q>}
                    <span className={`status ${x.isPassed === null ? 'wait' : x.isPassed ? 'good' : 'bad'}`}>
                      {x.score === null ? t('waitingResult') : t('scoreOf', { score: x.score, max: x.maxScore, pass: x.passScore })}
                    </span>
                    {a.isActive && !a.hidesResults && <button className="link" onClick={() => setOpen({ test: x })}>{t(x.isDone ? 'edit' : 'giveResult')}</button>}
                  </li>
                ))}
              </ul>
            )}
          </Card>
        )}
        {isHr && a.choice && <Choosing path={path} choice={a.choice} />}
        {a.interviews.length > 0 && <Panel application={a} onChange={isHr && a.isActive ? (interview) => setOpen({ interview }) : undefined} />}
        {(isSelecting || a.inquiries.length > 0) && (
          <Card title={t('inquiries')} actions={isHr && isSelecting && <button onClick={() => setOpen({ inquiry: undefined })}>{t('addInquiry')}</button>}>
            {a.inquiries.length === 0 ? <p className="hint">{t('inquiriesNote')}</p> : (
              <ul className="requests">
                {a.inquiries.map((x) => (
                  <li key={x.id}>
                    <b>{t(`inquiry.${x.kind}`)}</b><span>{x.contact}</span>
                    {x.notes && <q>{x.notes}</q>}
                    <span className={`status ${inquiryTones[x.state]}`}>{t(`inquiry.${x.state}`)}</span>
                    {isHr && x.state === 'Open' && <button className="link" onClick={() => setOpen({ inquiry: x })}>{t('giveResult')}</button>}
                  </li>
                ))}
              </ul>
            )}
          </Card>
        )}
        {offer && (
          <Card title={t('offer')} actions={<div className="actions">
            {isHr && (offer.state === 'Approved' || offer.state === 'Accepted') && a.isActive && <Link className="button" to={`/applications/${a.id}/letter`}>{t('offerLetter')}</Link>}
            <Link to={`/approvals/${offer.requestId}`}>{t('seeApproval')}</Link>
          </div>}>
            <Facts items={[
              [t('salary'), money(offer.salary, offer.currency)], [t('startDate'), date(offer.startDate)], [t('manager'), offer.manager],
              [t('answerBy'), offer.answerBy && date(offer.answerBy)], [t('state'), <Status value={offer.state === 'Submitted' ? offer.approval : offer.state} />], ...more('offerMore', offer.more),
            ]} />
          </Card>
        )}
        <Card title={t('steps')}>
          <ol className="steps">
            {a.moves.map((m, index) => (
              <li key={index}>
                <Status value={m.to} /> <span><bdi>{m.byName}</bdi> · <bdi>{time(m.at)}</bdi>{m.cause && m.cause !== 'Other' && ` · ${t(`cause.${m.cause}`)}`}</span>{m.reason && <q>{m.reason}</q>}
              </li>
            ))}
          </ol>
        </Card>
        {isHr && !a.isErased && (
          <div className="decision">
            <div className="actions end">
              {a.isActive && (
                <>
                  <button className="danger" onClick={() => setOpen({ step: 'Rejected' })}>{t('moveTo.Rejected')}</button>
                  <button onClick={() => setOpen({ step: 'Withdrawn' })}>{t('moveTo.Withdrawn')}</button>
                </>
              )}
              <button onClick={() => setOpen('pool')}>{t(a.pool ? 'pool.in' : 'pool.keep')}</button>
              {!a.isActive && <button className="danger" onClick={() => setOpen({ step: 'erase' })}>{t('erase')}</button>}
              {a.stage === 'Rejected' && a.requisition.state === 'Open' && <button onClick={() => setOpen({ step: 'Screening' })}>{t('moveTo.Screening')}</button>}
              {a.stage === 'Applied' && <button className="primary" disabled={move.isPending} onClick={() => move.mutate('Screening')}>{t('moveTo.Screening')}</button>}
              {a.stage === 'Screening' && <button className="primary" disabled={move.isPending} onClick={() => move.mutate('Interview')}>{t('moveTo.Interview')}</button>}
              {a.stage === 'Interview' && <button onClick={() => setOpen('times')}>{t('letChoose')}</button>}
              {a.stage === 'Interview' && <button className={canOffer ? '' : 'primary'} onClick={() => setOpen({ interview: undefined })}>{t('planInterview')}</button>}
              {canOffer && <button className="primary" onClick={() => setOpen({ step: 'offer' })}>{t('makeOffer')}</button>}
              {a.stage === 'Offer' && offer?.state === 'Approved' && (
                <>
                  <button disabled={answer.isPending} onClick={() => answer.mutate(false)}>{t('declined')}</button>
                  <button className="primary" disabled={answer.isPending} onClick={() => answer.mutate(true)}>{t('accepted')}</button>
                </>
              )}
              {a.stage === 'Offer' && offer?.state === 'Accepted' && <button className="primary" onClick={() => setOpen({ step: 'hire' })}>{t('hire')}</button>}
            </div>
          </div>
        )}
      </Page>
      {open === 'times' && <TimesDialog path={path} onClose={close} />}
      {open === 'pool' && <PoolDialog application={a} onClose={close} />}
      {open && typeof open === 'object' && 'step' in open && <StepDialog key={open.step} open={open.step} application={a} onClose={close} />}
      {open && typeof open === 'object' && 'interview' in open && <InterviewDialog path={path} interview={open.interview} onClose={close} />}
      {open && typeof open === 'object' && 'test' in open && <TestDialog path={path} test={open.test} canRemove={isHr} onClose={close} />}
      {open && typeof open === 'object' && 'inquiry' in open && <InquiryDialog path={path} inquiry={open.inquiry} onClose={close} />}
    </>
  );
}

type CandidateEmails = { isOn: boolean; items: { subject: string; at: string; state: 'Waiting' | 'Sent' | 'Failed' }[] };
const mailTones = { Waiting: 'wait', Sent: 'good', Failed: 'bad' };

/** What went to the candidate by email in the last weeks. Not shown while the company has no mail server. */
function CandidateMails({ path, canWrite }: { path: string; canWrite: boolean }) {
  const { t, time } = useI18n();
  const message = useMessage();
  const [writing, setWriting] = useState(false);
  const mails = useApi<CandidateEmails>(`${path}/emails`);
  const send = useSend((form: FormData) => api.post(`${path}/emails`, { subject: form.get('subject'), text: form.get('text') }), () => { message(t('mail.onItsWay')); setWriting(false); });
  if (!mails.data?.isOn) return null;
  return (
    <Card title={t('mail.title')} actions={canWrite && <button onClick={() => setWriting(true)}>{t('mail.write')}</button>}>
      {mails.data.items.length === 0 ? <p className="hint">{t('mail.none')}</p> : (
        <ul className="requests">{mails.data.items.map((m) => <li key={m.at + m.subject}><b>{m.subject}</b><span>{time(m.at)}</span><span className={`status ${mailTones[m.state]}`}>{t(`mail.state.${m.state}`)}</span></li>)}</ul>
      )}
      {writing && (
        <FormDialog title={t('mail.write')} submit={t('send')} onSubmit={(form) => send.mutate(form)} onClose={() => setWriting(false)} error={send.error} busy={send.isPending}>
          <div className="wide"><Field label={t('mail.subject')}><input name="subject" required maxLength={200} /></Field></div>
          <div className="wide"><Field label={t('mail.text')}><textarea name="text" rows={8} required maxLength={4000} /></Field></div>
        </FormDialog>
      )}
    </Card>
  );
}

function Checks({ application: a }: { application: Application }) {
  const { t } = useI18n();
  const message = useMessage();
  const [checks, setChecks] = useState<Check[]>(a.checks.length > 0 ? a.checks : a.criteria.map(() => ({ result: 'Unknown', evidence: '' })));
  const assistant = useApi<{ isSetUp: boolean }>('/assistant');
  const draft = useMutation({
    mutationFn: (readPicture: boolean) => api.post<{ checks: Check[] }>(`/recruitment/applications/${a.id}/checks/draft`, { readPicture }), onSuccess: (result) => setChecks(result.checks),
  });
  const send = useSend(() => api.put(`/recruitment/applications/${a.id}/checks`, { checks }), () => message(t('saved')));
  const change = (index: number, values: Partial<Check>) => setChecks(checks.map((c, i) => (i === index ? { ...c, ...values } : c)));
  return (
    <Card title={t('compareCv')} actions={a.isActive && a.cv && assistant.data?.isSetUp && (
      <button disabled={draft.isPending} onClick={() => draft.mutate(false)}>{draft.isPending ? t('thinking') : t('draftChecks')}</button>
    )}>
      {draft.data && !send.isSuccess && <p className="notice" role="status">{t('draftNote')}</p>}
      <form onSubmit={(event) => { event.preventDefault(); send.mutate(undefined); }}>
        <ul className="checks">
          {a.criteria.map((c, index) => (
            <li key={c.text}>
              <span>{c.text} {c.required && <span className="status wait">{t('required')}</span>}</span>
              <select aria-label={c.text} disabled={!a.isActive} value={checks[index].result} onChange={(e) => change(index, { result: e.target.value as Check['result'] })}>
                {(['Met', 'NotMet', 'Unknown'] as const).map((r) => <option key={r} value={r}>{t(r)}</option>)}
              </select>
              <input aria-label={`${c.text}: ${t('evidence')}`} placeholder={t('evidence')} maxLength={1000} disabled={!a.isActive}
                value={checks[index].evidence ?? ''} onChange={(e) => change(index, { evidence: e.target.value })} />
            </li>
          ))}
        </ul>
        <ErrorNote error={send.error ?? draft.error} />
        {(draft.error as { code?: string } | null)?.code === 'cv.scanned' && <button type="button" onClick={() => draft.mutate(true)}>{t('readScan')}</button>}
        <div className="actions end">
          {a.checkedByName && <span className="hint">{t('checkedBy', { name: a.checkedByName })}</span>}
          {a.isActive && <button disabled={send.isPending}>{t('save')}</button>}
        </div>
      </form>
    </Card>
  );
}

/** Every interviewer beside the others, one line for each criterion. */
function Panel({ application: a, onChange }: { application: Application; onChange?: (interview: InterviewRow) => void }) {
  const { t, n, time } = useI18n();
  const assistant = useApi<{ isSetUp: boolean }>('/assistant');
  const summary = useMutation({ mutationFn: () => api.post<Summary>(`/recruitment/applications/${a.id}/summary/draft`, {}) });
  const scored = a.interviews.filter((i) => i.recommendation);
  const average = (index: number) => {
    const given = scored.map((i) => i.ratings[index]).filter((r): r is number => typeof r === 'number');
    return given.length > 0 ? n(Math.round((given.reduce((sum, r) => sum + r, 0) / given.length) * 10) / 10) : '–';
  };
  return (
    <Card title={t('Interview')} actions={scored.length > 0 && !a.hidesResults && assistant.data?.isSetUp && (
      <button disabled={summary.isPending} onClick={() => summary.mutate()}>{summary.isPending ? t('thinking') : t('draftSummary')}</button>
    )}>
      <ErrorNote error={summary.error} />
      {summary.data && (
        <div className="notice">
          <p>{t('draftText')}</p>
          {(['for', 'against', 'open'] as const).map((key) => summary.data[key].length > 0 && (
            <div key={key}><h3>{t(`summary.${key}`)}</h3><ul className="criteria">{summary.data[key].map((x, i) => <li key={i}>{x}</li>)}</ul></div>
          ))}
        </div>
      )}
      {a.hidesResults && <p className="hint">{t('ownFirst')}</p>}
      <ul className="requests">
        {a.interviews.map((i) => (
          <li key={i.id}>
            <b>{i.interviewer}</b><span>{i.round && `${i.round} · `}{time(i.at)} · {t('minutesLong', { n: i.minutes })}{i.place && <> · <bdi>{i.place}</bdi></>}</span>
            {i.comment && <q>{i.comment}</q>}
            <span className={`status ${i.isCancelled ? '' : i.recommendation === 'Yes' ? 'good' : i.recommendation === 'No' ? 'bad' : 'wait'}`}>
              {i.isCancelled ? t('Cancelled') : i.recommendation ? t(i.recommendation) : i.isDone ? t('result') : t('waitingResult')}
            </span>
            {onChange && !i.isDone && !i.isCancelled && <button className="link" onClick={() => onChange(i)}>{t('edit')}</button>}
          </li>
        ))}
      </ul>
      {scored.some((i) => i.ratings.some((r) => r !== null)) && (
        <div className="scroll">
          <table className="ratings">
            <thead><tr><th>{t('criteria')}</th>{scored.map((i) => <th key={i.id}>{i.interviewer}{i.round && <small> {i.round}</small>}</th>)}<th>{t('average')}</th></tr></thead>
            <tbody>
              {a.criteria.map((c, index) => (
                <tr key={c.text}><td>{c.text}</td>{scored.map((i) => <td key={i.id}>{typeof i.ratings[index] === 'number' ? n(i.ratings[index]) : '–'}</td>)}<td><b>{average(index)}</b></td></tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Card>
  );
}

/** The value that a date and time field understands. */
const localMoment = (iso: string) => new Date(iso).toLocaleString('sv-SE').slice(0, 16).replace(' ', 'T');

function InterviewDialog({ path, interview, onClose }: { path: string; interview?: InterviewRow; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const [people, setPeople] = useState<Choice[]>([]);
  const send = useSend(async (form: FormData) => {
    const plan = { at: new Date(String(form.get('at'))).toISOString(), minutes: Number(form.get('minutes')), place: form.get('place'), tellCandidate: form.has('tellCandidate') };
    if (!interview) return api.post<{ busy: string[] }>(`${path}/interviews`, { ...plan, round: form.get('round'), interviewerIds: people.map((p) => p.id) });
    await api.put(`/recruitment/interviews/${interview.id}`, plan);
    return { busy: [] };
  }, ({ busy }) => {
    message(busy.length > 0 ? t('busyThen', { names: busy.join(', ') }) : t('saved'));
    onClose();
  });
  const emails = useApi<CandidateEmails>(`${path}/emails`);
  const [tell, setTell] = useState(true);
  const cancel = useSend(() => api.post(`/recruitment/interviews/${interview!.id}/cancel`, { tellCandidate: tell && !!emails.data?.isOn }), () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={interview ? `${t('Interview')}: ${interview.interviewer}` : t('planInterview')} submit={t('save')} onSubmit={(form) => send.mutate(form)} onClose={onClose}
      error={send.error ?? cancel.error} busy={send.isPending || (!interview && people.length === 0)}>
      {!interview && (
        <div className="wide">
          <PersonPicker label={t('interviewers')} value={null} onChange={(p) => p && setPeople([...people.filter((x) => x.id !== p.id), p])} />
          <ul className="chips">{people.map((p) => <li key={p.id}>{p.name}<button type="button" className="link" onClick={() => setPeople(people.filter((x) => x.id !== p.id))}>{t('remove')}</button></li>)}</ul>
        </div>
      )}
      <Field label={t('when')}><input name="at" type="datetime-local" required defaultValue={interview && localMoment(interview.at)} /></Field>
      <Field label={t('minutes')}><input name="minutes" type="number" min={5} max={600} required defaultValue={interview?.minutes ?? 60} /></Field>
      {!interview && <Field label={t('round')}><input name="round" maxLength={100} /></Field>}
      <Field label={t('placeOrLink')}><input name="place" maxLength={500} defaultValue={interview?.place ?? ''} /></Field>
      {emails.data?.isOn && <label className="wide"><input name="tellCandidate" type="checkbox" checked={tell} onChange={(e) => setTell(e.target.checked)} />{t('mail.tellCandidate')}</label>}
      {interview && <button type="button" className="danger" disabled={cancel.isPending} onClick={() => cancel.mutate(undefined)}>{t('cancelInterview')}</button>}
    </FormDialog>
  );
}

/** Times that wait for the candidate's choice. */
function Choosing({ path, choice }: { path: string; choice: NonNullable<Application['choice']> }) {
  const { t, time } = useI18n();
  const message = useMessage();
  const stop = useSend(() => api.remove(`${path}/times`), () => message(t('saved')));
  return (
    <Card title={t('waitingForChoice')} actions={<button disabled={stop.isPending} onClick={() => stop.mutate(undefined)}>{t('takeBack')}</button>}>
      <ErrorNote error={stop.error} />
      <ul className="chips">{choice.times.map((at) => <li key={at}>{time(at)}</li>)}</ul>
      <p className="hint">{choice.round && `${choice.round} · `}{t('minutesLong', { n: choice.minutes })}{choice.place && <> · <bdi>{choice.place}</bdi></>}</p>
    </Card>
  );
}

function TimesDialog({ path, onClose }: { path: string; onClose: () => void }) {
  const { t } = useI18n();
  const [people, setPeople] = useState<Choice[]>([]);
  const [times, setTimes] = useState(['', '', '']);
  const send = useSend((form: FormData) => api.post<{ code: string }>(`${path}/times`, {
    interviewerIds: people.map((p) => p.id), times: times.filter(Boolean).map((x) => new Date(x).toISOString()),
    round: form.get('round'), minutes: Number(form.get('minutes')), place: form.get('place'),
  }));
  if (send.data) return (
    <FormDialog title={t('letChoose')} submit={t('close')} onSubmit={onClose} onClose={onClose} error={null} busy={false}>
      <div className="wide"><p>{t('codeForCandidate')}</p><p className="code"><bdi>{send.data.code}</bdi></p></div>
    </FormDialog>
  );
  return (
    <FormDialog title={t('letChoose')} submit={t('send')} onSubmit={(form) => send.mutate(form)} onClose={onClose} error={send.error} busy={send.isPending || people.length === 0}>
      <p className="hint wide">{t('letChooseNote')}</p>
      <div className="wide">
        <PersonPicker label={t('interviewers')} value={null} onChange={(p) => p && setPeople([...people.filter((x) => x.id !== p.id), p])} />
        <ul className="chips">{people.map((p) => <li key={p.id}>{p.name}<button type="button" className="link" onClick={() => setPeople(people.filter((x) => x.id !== p.id))}>{t('remove')}</button></li>)}</ul>
      </div>
      {times.map((value, index) => (
        <Field key={index} label={t('timeN', { n: index + 1 })}><input type="datetime-local" required={index < 2} value={value} onChange={(e) => setTimes(times.map((x, i) => (i === index ? e.target.value : x)))} /></Field>
      ))}
      {times.length < 12 && <div className="wide"><button type="button" onClick={() => setTimes([...times, ''])}>{t('addTime')}</button></div>}
      <Field label={t('minutes')}><input name="minutes" type="number" min={5} max={600} required defaultValue={60} /></Field>
      <Field label={t('round')}><input name="round" maxLength={100} /></Field>
      <Field label={t('placeOrLink')}><input name="place" maxLength={500} /></Field>
    </FormDialog>
  );
}

function TestDialog({ path, test, canRemove, onClose }: { path: string; test?: TestRow; canRemove: boolean; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const done = () => { message(t('saved')); onClose(); };
  const send = useSend((form: FormData) => test
    ? api.put(`/recruitment/tests/${test.id}/result`, { score: Number(form.get('score')), comment: form.get('comment') })
    : api.post(`${path}/tests`, {
      title: form.get('title'), instructions: form.get('instructions'), dueOn: form.get('dueOn') || null, maxScore: Number(form.get('maxScore')), passScore: Number(form.get('passScore')),
    }), done);
  const remove = useSend(() => api.remove(`/recruitment/tests/${test!.id}`), done);
  return (
    <FormDialog title={test?.title ?? t('addTest')} submit={t('save')} onSubmit={(form) => send.mutate(form)} onClose={onClose} error={send.error ?? remove.error} busy={send.isPending}>
      {test ? (
        <>
          <Field label={t('scoreUpTo', { max: test.maxScore })}><input name="score" type="number" min={0} max={test.maxScore} step="0.01" required defaultValue={test.score ?? ''} /></Field>
          <div className="wide"><Field label={t('note')}><textarea name="comment" maxLength={2000} defaultValue={test.comment ?? ''} /></Field></div>
          {canRemove && !test.isDone && <button type="button" className="danger" onClick={() => remove.mutate(undefined)}>{t('remove')}</button>}
        </>
      ) : (
        <>
          <Field label={t('testName')}><input name="title" required maxLength={200} /></Field>
          <Field label={t('dueOn')}><input name="dueOn" type="date" /></Field>
          <Field label={t('maxScore')}><input name="maxScore" type="number" min={1} max={1000} required defaultValue={100} /></Field>
          <Field label={t('passScore')}><input name="passScore" type="number" min={0} max={1000} required defaultValue={60} /></Field>
          <div className="wide"><Field label={t('instructions')}><textarea name="instructions" maxLength={2000} /></Field></div>
          <p className="hint wide">{t('testNote')}</p>
        </>
      )}
    </FormDialog>
  );
}

function InquiryDialog({ path, inquiry, onClose }: { path: string; inquiry?: InquiryRow; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const done = () => { message(t('saved')); onClose(); };
  const send = useSend((form: FormData) => inquiry
    ? api.put(`/recruitment/inquiries/${inquiry.id}/result`, { state: form.get('state'), notes: form.get('notes') })
    : api.post(`${path}/inquiries`, { kind: form.get('kind'), contact: form.get('contact'), consent: form.has('consent') }), done);
  const remove = useSend(() => api.remove(`/recruitment/inquiries/${inquiry!.id}`), done);
  return (
    <FormDialog title={inquiry ? t(`inquiry.${inquiry.kind}`) : t('addInquiry')} submit={t('save')} onSubmit={(form) => send.mutate(form)} onClose={onClose} error={send.error ?? remove.error} busy={send.isPending}>
      {inquiry ? (
        <>
          <p className="wide">{inquiry.contact}</p>
          <Field label={t('result')}>
            <select name="state" required><option value="">{t('choose')}</option>{(['Clear', 'Concern'] as const).map((s) => <option key={s} value={s}>{t(`inquiry.${s}`)}</option>)}</select>
          </Field>
          <div className="wide"><Field label={t('whatFound')}><textarea name="notes" required maxLength={2000} /></Field></div>
          <button type="button" className="danger" onClick={() => remove.mutate(undefined)}>{t('remove')}</button>
        </>
      ) : (
        <>
          <Field label={t('kind')}><select name="kind">{inquiryKinds.map((k) => <option key={k} value={k}>{t(`inquiry.${k}`)}</option>)}</select></Field>
          <Field label={t('whoIsAsked')}><input name="contact" required maxLength={500} /></Field>
          <label className="wide"><input name="consent" type="checkbox" required />{t('inquiryConsent')}</label>
        </>
      )}
    </FormDialog>
  );
}

function StepDialog({ open, application: a, onClose }: { open: Extract<Open, { step: unknown }>['step']; application: Application; onClose: () => void }) {
  const { t, label } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const [person, setPerson] = useState<Choice | null>(open === 'offer' && a.offer?.managerId ? { id: a.offer.managerId, name: a.offer.manager ?? '' } : null);
  const [cause, setCause] = useState<EndCause | ''>(open === 'Withdrawn' ? 'CandidateWithdrew' : '');
  const reasons = useApi<Reason[]>('/event-reasons', open === 'hire');
  // What the requisition says is a good start for the offer.
  const wanted = useApi<Requisition>(`/recruitment/requisitions/${a.requisition.id}`, open === 'offer');
  const path = `/recruitment/applications/${a.id}`;
  const send = useSend((form: FormData) => {
    const v = Object.fromEntries(form) as Record<string, string>;
    switch (open) {
      case 'offer': return api.post<{ employmentId?: string }>(`${path}/offer`,
        { salary: Number(v.salary), currency: v.currency, startDate: v.startDate, answerBy: v.answerBy || null, managerId: person?.id ?? null, more: readMore('offerMore', form) });
      case 'hire': return api.post<{ employmentId?: string }>(`${path}/hire`, v);
      case 'erase': return api.post<{ employmentId?: string }>(`/recruitment/candidates/${a.candidateId}/erase`, {});
      default: return api.post<{ employmentId?: string }>(`${path}/stage`, { to: open, reason: v.reason, cause: cause || null });
    }
  }, (result) => {
    message(t('saved'));
    onClose();
    if (result.employmentId) navigate(`/employees/${result.employmentId}?tab=tasks`);
  });
  const titles = { offer: 'makeOffer', hire: 'hire', erase: 'erase', Rejected: 'moveTo.Rejected', Withdrawn: 'moveTo.Withdrawn', Screening: 'moveTo.Screening' } as const;
  return (
    <FormDialog title={t(titles[open])} submit={open === 'offer' ? t('submit') : open === 'erase' ? t('erase') : t('save')} onSubmit={(form) => send.mutate(form)}
      onClose={onClose} error={send.error} busy={send.isPending}>
      {open === 'offer' && (
        <>
          <Field label={t('salary')}><input name="salary" type="number" min={1} step="0.01" required defaultValue={a.offer?.salary} /></Field>
          <Field label={t('currency')}><input name="currency" required pattern="[A-Z]{3}" defaultValue={a.offer?.currency ?? 'BDT'} /></Field>
          <Field label={t('startDate')}><input name="startDate" type="date" required defaultValue={a.offer?.startDate} /></Field>
          <Field label={t('answerBy')}><input name="answerBy" type="date" defaultValue={a.offer?.answerBy ?? ''} /></Field>
          <PersonPicker label={t('manager')} value={person} onChange={setPerson} />
          {wanted.data !== undefined || wanted.error ? <MoreInputs form="offerMore" start={a.offer?.more ?? { employmentType: wanted.data?.more?.employmentType, benefits: wanted.data?.more?.benefits, probationMonths: 6 }} /> : null}
          <p className="hint wide">{t('afterAll')}</p>
        </>
      )}
      {open === 'hire' && (
        <>
          <Field label={t('employeeNo')}><input name="employeeNo" required maxLength={200} /></Field>
          <Field label={t('reason')}>
            <select name="reasonCode" required>
              <option value="">{t('choose')}</option>
              {reasons.data?.filter((r) => r.event === 'Hire').map((r) => <option key={r.code} value={r.code}>{label(`reason.${r.code}`, r.name)}</option>)}
            </select>
          </Field>
          <p className="hint wide">{t('hireNote')}</p>
        </>
      )}
      {open === 'erase' && <p className="wide">{t('eraseNote')}</p>}
      {(open === 'Rejected' || open === 'Withdrawn') && (
        <Field label={t('reason')}>
          <select required value={cause} onChange={(e) => setCause(e.target.value as EndCause)}>
            <option value="">{t('choose')}</option>{causes.map((c) => <option key={c} value={c}>{t(`cause.${c}`)}</option>)}
          </select>
        </Field>
      )}
      {(open === 'Rejected' || open === 'Withdrawn' || open === 'Screening') && (
        <div className="wide"><Field label={open === 'Screening' ? t('reason') : t('note')}><textarea name="reason" required={open === 'Screening' || cause === 'Other'} maxLength={1000} /></Field></div>
      )}
    </FormDialog>
  );
}
