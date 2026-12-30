import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { api, useApi, type Channel, type Criterion, type HiringReport, type HiringSettings, type Me, type Requisition, type RequisitionRow, type Stage } from '../api';
import { useI18n } from '../i18n';
import { MoreInputs, readMore, useMoreFacts } from '../more';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, PersonPicker, Status, Tabs, today, useMessage, useSend, type Choice } from '../ui';
import { Criteria } from './Approvals';
import { PositionField } from './Employees';
import { Pool } from './Pool';

export function Recruitment({ me }: { me: Me }) {
  const { t, n, date } = useI18n();
  const [asking, setAsking] = useState(false);
  const [tab, setTab] = useState<'requisitions' | 'pool' | 'report' | 'settings'>('requisitions');
  const requisitions = useApi<RequisitionRow[]>('/recruitment/requisitions');
  const names: [typeof tab, string][] = [['requisitions', t('requisitions')], ...(me.roles.includes('HrAdmin') ? [['pool', t('pool')]] as ['pool', string][] : []), ['report', t('report')],
    ...(me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead') ? [['settings', t('settings')]] as ['settings', string][] : [])];
  return (
    <Page title={t('recruitment')} note={t('openPositions')}
      actions={(me.isManager || me.roles.includes('HrAdmin')) && <button className="primary" onClick={() => setAsking(true)}>{t('newRequisition')}</button>}>
      <Tabs names={names} current={tab} onChange={setTab} />
      {tab === 'report' && <Report />}
      {tab === 'pool' && <Pool />}
      {tab === 'settings' && <Settings canEdit={me.roles.includes('HrAdmin')} />}
      {tab === 'requisitions' && <Card>
        <Loaded query={requisitions}>{(rows) => rows.length === 0 ? <p className="empty">{t('nothingWaiting')}</p> : (
          <div className="scroll">
            <table>
              <thead><tr>{(['number', 'position', 'department', 'seatsWanted', 'candidates', 'neededBy', 'state'] as const).map((h) => <th key={h}>{t(h)}</th>)}</tr></thead>
              <tbody>
                {rows.map((r) => (
                  <tr key={r.id}>
                    <td><Link to={`/recruitment/${r.id}`}><bdi>{r.number}</bdi></Link></td><td>{r.position}</td><td>{r.department}</td>
                    <td>{t('hiredOf', { hired: r.hired, seats: r.seats })}</td><td>{n(r.candidates)}</td><td>{date(r.neededBy)}</td>
                    <td><RequisitionStatus requisition={r} /> {r.isPublished && r.publishedUntil! >= today() && <span className="status good">{t('jobPublished')}</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}</Loaded>
      </Card>}
      {asking && <RequisitionDialog me={me} onClose={() => setAsking(false)} />}
    </Page>
  );
}

/** Until it is approved, what matters is where the approval stands. */
function RequisitionStatus({ requisition: r }: { requisition: Pick<RequisitionRow, 'state' | 'approval'> }) {
  return <Status value={r.state === 'Submitted' ? r.approval : r.state} />;
}

function RequisitionDialog({ me, requisition, onClose }: { me: Me; requisition?: Requisition; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const [criteria, setCriteria] = useState<Criterion[]>(requisition?.criteria ?? [{ text: '', required: true }]);
  const [manager, setManager] = useState<Choice | null>(null);
  const [description, setDescription] = useState(requisition?.description ?? '');
  const [positionId, setPositionId] = useState(requisition?.positionId ?? '');
  const [note, setNote] = useState(requisition?.reason ?? '');
  const assistant = useApi<{ isSetUp: boolean }>('/assistant');
  const draft = useMutation({
    mutationFn: () => api.post<{ description: string; criteria: Criterion[] }>('/recruitment/requisitions/draft', { positionId, note }),
    onSuccess: (result) => { setDescription(result.description); if (result.criteria.length > 0) setCriteria(result.criteria); },
  });
  const isHr = me.roles.includes('HrAdmin');
  const send = useSend(
    (body: object) => api.post<{ id: string }>(`/recruitment/requisitions${requisition ? `/${requisition.id}/resubmit` : ''}`, body),
    ({ id }) => {
      message(t('sent'));
      onClose();
      navigate(`/recruitment/${id}`);
    });
  const submit = (form: FormData) => {
    const { seats, ...texts } = Object.fromEntries(form);
    send.mutate({
      ...texts, positionId, hiringManagerId: requisition?.hiringManagerId ?? manager?.id ?? null,
      more: readMore('reqMore', form), seats: Number(seats), criteria: criteria.filter((c) => c.text.trim()),
    });
  };
  const change = (index: number, values: Partial<Criterion>) => setCriteria(criteria.map((c, i) => (i === index ? { ...c, ...values } : c)));
  return (
    <FormDialog title={requisition?.number ?? t('newRequisition')} submit={t('submit')} onSubmit={submit} onClose={onClose} error={send.error ?? draft.error} busy={send.isPending}>
      {!requisition && <PositionField name="positionId" label={t('position')} onChange={setPositionId} />}
      {!requisition && isHr && <PersonPicker label={t('hiringManager')} value={manager} onChange={setManager} />}
      <Field label={t('seatsWanted')}><input name="seats" type="number" min={1} max={1000} required defaultValue={requisition?.seats ?? 1} /></Field>
      <Field label={t('neededBy')}><input name="neededBy" type="date" required defaultValue={requisition?.neededBy} /></Field>
      <div className="wide"><Field label={t('whyNeeded')}><input name="reason" required maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} /></Field></div>
      {assistant.data?.isSetUp && (
        <div className="wide">
          <button type="button" disabled={!positionId || draft.isPending} onClick={() => draft.mutate()}>{draft.isPending ? t('thinking') : t('draftJob')}</button>
          <p className="hint">{t(draft.data ? 'draftText' : 'draftJobNote')}</p>
        </div>
      )}
      <div className="wide"><Field label={t('jobDescription')}><textarea name="description" required maxLength={8000} value={description} onChange={(e) => setDescription(e.target.value)} /></Field></div>
      <fieldset className="wide">
        <legend>{t('criteria')}</legend>
        <p className="hint">{t('criteriaNote')}</p>
        {criteria.map((c, index) => (
          <div key={index} className="criterion">
            <input aria-label={t('criteria')} required={index === 0} maxLength={300} value={c.text} onChange={(e) => change(index, { text: e.target.value })} />
            <label><input type="checkbox" checked={c.required} onChange={(e) => change(index, { required: e.target.checked })} />{t('required')}</label>
            {criteria.length > 1 && <button type="button" className="link" onClick={() => setCriteria(criteria.filter((_, i) => i !== index))}>{t('remove')}</button>}
          </div>
        ))}
        {criteria.length < 15 && <button type="button" onClick={() => setCriteria([...criteria, { text: '', required: false }])}>{t('addCriterion')}</button>}
      </fieldset>
      <fieldset className="wide"><legend>{t('whatWeOffer')}</legend><div className="form"><MoreInputs form="reqMore" start={requisition?.more} /></div></fieldset>
    </FormDialog>
  );
}

const columns: Stage[] = ['Applied', 'Screening', 'Interview', 'Offer', 'Hired'];

export function RequisitionPage({ me }: { me: Me }) {
  const more = useMoreFacts();
  const { id } = useParams();
  const { t, n, date } = useI18n();
  const message = useMessage();
  const [open, setOpen] = useState<'edit' | 'candidate' | 'posting' | 'pool'>();
  const requisition = useApi<Requisition>(`/recruitment/requisitions/${id}`);
  const close = useSend(() => api.post(`/recruitment/requisitions/${id}/close`, {}), () => message(t('saved')));
  const isHr = me.roles.includes('HrAdmin');
  return (
    <Loaded query={requisition}>{(r) => {
      const ended = r.applications.filter((a) => a.stage === 'Rejected' || a.stage === 'Withdrawn');
      return (
        <Page title={r.position} note={<><bdi>{r.number}</bdi> · {t('hiredOf', { hired: r.hired, seats: r.seats })} <RequisitionStatus requisition={r} /></>} actions={
          <>
            <Link className="button" to={`/approvals/${r.requestId}`}>{t('seeApproval')}</Link>
            {isHr && r.state !== 'Closed' && <button disabled={close.isPending} onClick={() => close.mutate(undefined)}>{t('close')}</button>}
            {r.approval === 'Returned' && <button className="primary" onClick={() => setOpen('edit')}>{t('editAndResend')}</button>}
            {isHr && r.state === 'Open' && <button onClick={() => setOpen('posting')}>{t(r.isPublished ? 'changePosting' : 'publishJob')}</button>}
            {isHr && r.state === 'Open' && <button onClick={() => setOpen(open === 'pool' ? undefined : 'pool')}>{t('fromPool')}</button>}
            {isHr && r.state === 'Open' && <button className="primary" onClick={() => setOpen('candidate')}>{t('addCandidate')}</button>}
          </>
        }>
          <ErrorNote error={close.error} />
          {r.isPublished && r.state === 'Open' && (r.publishedUntil! >= today()
            ? <p className="notice">{t('publishedUntil', { date: date(r.publishedUntil!) })}</p> : <p className="notice">{t('postingOver', { date: date(r.publishedUntil!) })}</p>)}
          {open === 'pool' && <Pool requisitionId={r.id} />}
          {r.state !== 'Submitted' && (
            <div className="pipeline">
              {columns.map((stage) => {
                const here = r.applications.filter((a) => a.stage === stage);
                return (
                  <section key={stage}>
                    <h2><span>{t(stage)}</span><span>{n(here.length)}</span></h2>
                    {here.map((a) => (
                      <Link key={a.id} to={`/applications/${a.id}`}>
                        <b>{a.fullName}</b>
                        <small>{a.isChecked ? t('criteriaMet', { met: a.met, all: r.criteria.length }) : t('notChecked')}<br />{t(`channel.${a.channel}`)}</small>
                      </Link>
                    ))}
                  </section>
                );
              })}
            </div>
          )}
          <Card title={t('jobDescription')}>
            <p className="long">{r.description}</p>
            <h3>{t('criteria')}</h3>
            <Criteria list={r.criteria} />
            <h3>{t('requisition')}</h3>
            <Facts items={[
              [t('department'), r.department], [t('grade'), r.grade], [t('hiringManager'), r.hiringManager], [t('neededBy'), date(r.neededBy)], [t('whyNeeded'), r.reason], ...more('reqMore', r.more),
            ]} />
          </Card>
          {ended.length > 0 && (
            <Card title={t('ended')}>
              <ul className="requests">{ended.map((a) => <li key={a.id}><Link to={`/applications/${a.id}`}>{a.fullName}</Link><Status value={a.stage} /></li>)}</ul>
            </Card>
          )}
          {open === 'edit' && <RequisitionDialog me={me} requisition={r} onClose={() => setOpen(undefined)} />}
          {open === 'posting' && <PostingDialog requisition={r} onClose={() => setOpen(undefined)} />}
          {open === 'candidate' && <CandidateDialog requisitionId={r.id} onClose={() => setOpen(undefined)} />}
        </Page>
      );
    }}</Loaded>
  );
}

const channels: Channel[] = ['JobBoard', 'Agency', 'SocialMedia', 'Referral', 'WalkIn', 'CareerPage', 'Other'];

function PostingDialog({ requisition: r, onClose }: { requisition: Requisition; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((body: object) => api.put(`/recruitment/requisitions/${r.id}/posting`, body), () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={t('publishJob')} submit={t(r.isPublished ? 'save' : 'publishJob')} onSubmit={(form) => send.mutate({ isPublished: true, until: form.get('until'), place: form.get('place') })}
      onClose={onClose} error={send.error} busy={send.isPending}>
      <Field label={t('applyBy')}><input name="until" type="date" required min={today()} defaultValue={r.publishedUntil ?? ''} /></Field>
      <Field label={t('place')}><input name="place" maxLength={200} defaultValue={r.place ?? ''} /></Field>
      <p className="hint wide">{t('publishNote')}</p>
      {r.isPublished && <button type="button" className="danger" disabled={send.isPending} onClick={() => send.mutate({ isPublished: false })}>{t('unpublish')}</button>}
    </FormDialog>
  );
}

/** Answers only. An offer that still waits says nothing yet. */
const acceptance = ({ offers: o }: HiringReport) => (o.accepted + o.declined === 0 ? null : Math.round((o.accepted / (o.accepted + o.declined)) * 100));

function Report() {
  const { t, n } = useI18n();
  const [from, setFrom] = useState(() => new Date(Date.now() - 364 * 86_400_000).toLocaleDateString('sv-SE'));
  const [to, setTo] = useState(today());
  const report = useApi<HiringReport>(`/recruitment/report?from=${from}&to=${to}`, from !== '' && to !== '');
  const bars = (rows: { name: string; count: number; note?: string }[]) => {
    const most = Math.max(1, ...rows.map((r) => r.count));
    return rows.length === 0 ? <p className="hint">{t('noData')}</p> : (
      <ul className="bars wide-names">{rows.map((r) => <li key={r.name}><span>{r.name}</span><i style={{ inlineSize: `${(r.count / most) * 100}%` }} /><b>{n(r.count)}{r.note && <small> {r.note}</small>}</b></li>)}</ul>
    );
  };
  return (
    <>
      <div className="filters">
        <Field label={t('appliedFrom')}><input type="date" required value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label={t('to')}><input type="date" required value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      </div>
      <Loaded query={report}>{(r) => (
        <>
          <div className="kpis">
            {([['openRequisitions', r.openRequisitions], ['openSeats', r.openSeats], ['lateRequisitions', r.lateRequisitions], ['daysToHire', r.daysToHire], ['daysToFill', r.daysToFill], ['offersAccepted', acceptance(r)]] as const).map(([key, value]) => (
              <div key={key} className="card"><span>{t(key)}</span><strong>{value === null ? '–' : key === 'offersAccepted' ? t('percent', { n: value }) : n(value)}</strong></div>
            ))}
          </div>
          <div className="columns">
            <Card title={t('funnel')}>{bars(r.funnel.map((s, i) => ({
              name: t(s.stage), count: s.count, note: i > 0 && r.funnel[0].count > 0 ? t('percent', { n: Math.round((s.count / r.funnel[0].count) * 100) }) : undefined,
            })))}</Card>
            <Card title={t('cameFrom')}>{bars(r.channels.map((c) => ({ name: t(`channel.${c.channel}`), count: c.applied, note: c.hired > 0 ? t('hiredN', { n: c.hired }) : undefined })))}</Card>
            <Card title={t('whereTheyWait')}><p className="hint">{t('waitNote')}</p>{bars(r.waits.map((w) => ({ name: t(w.stage), count: w.days, note: t('waitOf', { n: w.count }) })))}</Card>
            <Card title={t('whyEnded')}>{bars(r.causes.map((c) => ({ name: t(`cause.${c.cause}`), count: c.count })))}</Card>
          </div>
        </>
      )}</Loaded>
    </>
  );
}

function Settings({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const message = useMessage();
  const settings = useApi<HiringSettings>('/recruitment/settings');
  const send = useSend((form: FormData) => api.put('/recruitment/settings', { ...Object.fromEntries(form), isCareerPageOn: form.has('isCareerPageOn') }), () => message(t('saved')));
  return (
    <Loaded query={settings}>{(s) => {
      const address = `${location.origin}/careers/${s.company}`;
      return (
        <form onSubmit={(event) => { event.preventDefault(); send.mutate(new FormData(event.currentTarget)); }}>
          <Card title={t('careerPage')} actions={s.isCareerPageOn && <a className="button" href={address} target="_blank" rel="noreferrer">{t('openCareerPage')}</a>}>
            <label><input name="isCareerPageOn" type="checkbox" defaultChecked={s.isCareerPageOn} disabled={!canEdit} />{t('careerPageOn')}</label>
            <p className="hint">{t('careerPageNote')} <bdi>{address}</bdi></p>
            {s.isCareerPageOn && <p className="hint">{t('jobFeedNote')} <bdi>{`${location.origin}/api/v1/careers/${s.company}/jobs.xml`}</bdi></p>}
            <div className="form">
              <Field label={t('introEn')}><textarea name="intro" maxLength={8000} defaultValue={s.intro ?? ''} readOnly={!canEdit} /></Field>
              <Field label={t('introBn')}><textarea name="introBn" lang="bn" maxLength={8000} defaultValue={s.introBn ?? ''} readOnly={!canEdit} /></Field>
            </div>
          </Card>
          <Card title={t('offerLetter')}>
            <p className="hint">{t('letterFields')} <bdi>{'{candidate} {company} {position} {department} {grade} {manager} {salary} {start} {answerBy} {terms} {today} {number}'}</bdi></p>
            <div className="form">
              <Field label={t('letterEn')}><textarea name="letter" className="tall" maxLength={8000} defaultValue={s.letter} readOnly={!canEdit} /></Field>
              <Field label={t('letterBn')}><textarea name="letterBn" className="tall" lang="bn" maxLength={8000} defaultValue={s.letterBn} readOnly={!canEdit} /></Field>
            </div>
          </Card>
          <ErrorNote error={send.error} />
          {canEdit && <div className="actions end"><button className="primary" disabled={send.isPending}>{t('save')}</button></div>}
        </form>
      );
    }}</Loaded>
  );
}

function CandidateDialog({ requisitionId, onClose }: { requisitionId: string; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((form: FormData) => api.post(`/recruitment/requisitions/${requisitionId}/applications`, form), () => {
    message(t('saved'));
    onClose();
  });
  return (
    <FormDialog title={t('addCandidate')} submit={t('save')} onSubmit={(form) => send.mutate(form)} onClose={onClose} error={send.error} busy={send.isPending}>
      <Field label={t('fullName')}><input name="fullName" required maxLength={200} /></Field>
      <Field label={t('email')}><input name="email" type="email" required maxLength={200} /></Field>
      <Field label={t('phone')}><input name="phone" type="tel" maxLength={200} /></Field>
      <Field label={t('source')}><select name="channel" required><option value="">{t('choose')}</option>{channels.map((c) => <option key={c} value={c}>{t(`channel.${c}`)}</option>)}</select></Field>
      <Field label={t('sourceDetail')}><input name="source" maxLength={200} /></Field>
      <div className="wide"><Field label={t('cv')}><input name="cv" type="file" accept=".pdf,.docx" /></Field></div>
      <label className="wide"><input name="consent" type="checkbox" value="true" required />{t('consent')}</label>
    </FormDialog>
  );
}
