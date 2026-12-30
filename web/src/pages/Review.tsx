import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, useApi, type Mark, type PerformanceSetup, type ReviewDetail, type ReviewText, type ScaleStep } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, PersonPicker, useMessage, useSave, useSend, type Choice } from '../ui';
import { Progress, useAmount } from './Goals';
import { RatingDialog, useStep } from './Performance';

const words = ['strengths', 'improve', 'comment'] as const;
const empty: ReviewText = { goals: [], competencies: [], strengths: null, improve: null, comment: null };

export function ReviewPage() {
  const { id } = useParams();
  const review = useApi<ReviewDetail>(`/performance/reviews/${id}`);
  const setup = useApi<PerformanceSetup>('/performance/setup');
  return <Loaded query={setup}>{(s) => <Loaded query={review}>{(r) => <Review review={r} setup={s} />}</Loaded>}</Loaded>;
}

function Review({ review: r, setup }: { review: ReviewDetail; setup: PerformanceSetup }) {
  const { t, n, date, time } = useI18n();
  const step = useStep();
  const [handing, setHanding] = useState(false);
  const [rating, setRating] = useState(false);
  const ratings = setup.settings.ratings;
  const read = useSave((form) => api.post(`/performance/reviews/${r.id}/read`, { answer: form.get('answer') }));
  const isRunning = r.cycle.state === 'Reviews' || r.cycle.state === 'Calibration';
  return (
    <>
      <Link to={`/performance?tab=${r.isSelf ? 'mine' : r.isReviewer ? 'team' : 'all'}&cycle=${r.cycle.id}`}>{t('goBack')}</Link>
      <Page title={`${t('review')}: ${r.employee}`} note={`${r.cycle.name} · ${t(`cycle.${r.cycle.state}`)}`}
        actions={<>
          <Link className="button" to={`/performance/goals/${r.cycle.id}/${r.employmentId}`}>{t('goals')}</Link>
          {r.canManage && <button onClick={() => setHanding(true)}>{t(r.state === 'Written' ? 'reopenReview' : 'otherReviewer')}</button>}
          {r.canSetFinal && <button className="primary" onClick={() => setRating(true)}>{t('changeRating')}</button>}
        </>}>
        <Card>
          <Facts items={[
            [t('reviewer'), r.reviewer], [t('ownReview'), r.selfAt ? time(r.selfAt) : isRunning && t('dueBy', { date: date(r.cycle.selfDue) })],
            [t('managerReview'), r.managerAt ? time(r.managerAt) : isRunning && t('dueBy', { date: date(r.cycle.managerDue) })],
            ...(r.final !== null ? [[t('rating'), <b>{n(r.final)} · {step(ratings, r.final)}</b>], [t('score'), r.score !== null && n(r.score)]] as [string, React.ReactNode][] : []),
          ]} />
          {r.finalNote && <p className="notice">{t('ratingWasChanged')}: {r.finalNote}</p>}
        </Card>
        {(r.self && !r.canWriteSelf || r.manager && !r.canWriteManager || r.colleagues) && <Overview review={r} ratings={ratings} />}
        {r.canWriteSelf && <Writing key="self" review={r} ratings={ratings} part="self" />}
        {r.canWriteManager && <Writing key="manager" review={r} ratings={ratings} part="manager" canDraft={setup.canDraft} />}
        {(r.canAsk || r.givers.length > 0) && <Givers review={r} ratings={ratings} />}
        {r.canAnswer && (
          <form onSubmit={(e) => { e.preventDefault(); read.mutate(new FormData(e.currentTarget)); }}>
            <Card title={t('yourAnswer')}>
              <Field label={t('answerOptional')}><textarea name="answer" maxLength={1000} /></Field><ErrorNote error={read.error} />
              <div className="actions end"><button className="primary" disabled={read.isPending}>{t('confirmReadReview')}</button></div>
            </Card>
          </form>
        )}
        {r.answer && <Card title={t('answerOfEmployee')}><p className="long">{r.answer}</p></Card>}
      </Page>
      {handing && <HandDialog review={r} onClose={() => setHanding(false)} />}
      {rating && <RatingDialog reviewId={r.id} name={r.employee} score={r.score!} final={r.final!} note={r.finalNote} ratings={ratings} onClose={() => setRating(false)} />}
    </>
  );
}

/** The marks side by side, then the words. */
function Overview({ review: r, ratings }: { review: ReviewDetail; ratings: ScaleStep[] }) {
  const { t, n } = useI18n();
  const step = useStep();
  const amount = useAmount();
  const parts = [...(r.self && !r.canWriteSelf ? [[r.self, t('ownReview')]] : []), ...(r.manager && !r.canWriteManager ? [[r.manager, t('managerReview')]] : [])] as [ReviewText, string][];
  const cell = (marks: Mark[], of: string) => {
    const mark = marks.find((m) => m.of === of);
    return mark ? <><b>{n(mark.value)}</b> {step(ratings, mark.value)}{mark.note && <><br /><small>{mark.note}</small></>}</> : '–';
  };
  return (
    <Card title={t('marksAndWords')}>
      <div className="scroll">
        <table>
          <thead><tr><th />{parts.map(([, name]) => <th key={name}>{name}</th>)}{r.colleagues && <th>{t('colleaguesN', { n: r.colleagues.count })}</th>}</tr></thead>
          <tbody>
            {r.goals.map((g) => <tr key={g.key}><td><b>{g.data.title}</b><br /><small>{t('weight')}: {t('percent', { n: n(g.data.weight) })} · {amount(g.actual, g.data.unit)} / {amount(g.data.target, g.data.unit)}</small></td>{parts.map(([p, name]) => <td key={name}>{cell(p.goals, g.key)}</td>)}{r.colleagues && <td>–</td>}</tr>)}
            {r.competencies.map((c) => {
              const average = r.colleagues?.marks.find((m) => m.of === c.id)?.average;
              return <tr key={c.id}><td><b>{c.name}</b>{c.about && <><br /><small>{c.about}</small></>}</td>{parts.map(([p, name]) => <td key={name}>{cell(p.competencies, c.id)}</td>)}{r.colleagues && <td>{average === undefined ? '–' : t('averageOf', { n: n(average) })}</td>}</tr>;
            })}
          </tbody>
        </table>
      </div>
      <div className="columns">
        {parts.map(([p, name]) => <section key={name}><h3>{name}</h3><Words text={p} /></section>)}
        {r.colleagues && <section><h3>{t('whatColleaguesSay')}</h3><Words text={{ ...empty, strengths: r.colleagues.strengths.join('\n\n'), improve: r.colleagues.improve.join('\n\n') }} /></section>}
      </div>
    </Card>
  );
}

function Words({ text }: { text: ReviewText }) {
  const { t } = useI18n();
  const said = words.filter((w) => text[w]);
  return said.length === 0 ? <p className="hint">{t('nothingWritten')}</p> : <>{said.map((w) => <div key={w}><small>{t(`review.${w}`)}</small><p className="long">{text[w]}</p></div>)}</>;
}

/** A row of buttons per line, with room for a remark. */
export function Marks({ lines, marks, steps, onChange }: { lines: { of: string; name: string; note?: React.ReactNode }[]; marks: Mark[]; steps: ScaleStep[]; onChange: (marks: Mark[]) => void }) {
  const { t, n } = useI18n();
  const step = useStep();
  const set = (of: string, part: Partial<Mark>) => onChange(marks.some((m) => m.of === of) ? marks.map((m) => (m.of === of ? { ...m, ...part } : m)) : [...marks, { of, value: 0, note: null, ...part }]);
  return (
    <>
      {lines.map((l) => {
        const mark = marks.find((m) => m.of === l.of);
        return (
          <div key={l.of} className="rate" role="group" aria-label={l.name}>
            <span><b>{l.name}</b>{l.note && <><br /><small>{l.note}</small></>}</span>
            {steps.map((s) => <button key={s.value} type="button" title={step(steps, s.value)} aria-label={`${n(s.value)} ${step(steps, s.value)}`} aria-pressed={mark?.value === s.value} onClick={() => set(l.of, { value: mark?.value === s.value ? 0 : s.value })}>{n(s.value)}</button>)}
            <input aria-label={`${t('remark')}: ${l.name}`} placeholder={t('remark')} maxLength={1000} value={mark?.note ?? ''} onChange={(e) => set(l.of, { note: e.target.value || null })} />
          </div>
        );
      })}
    </>
  );
}

const Scale = ({ steps }: { steps: ScaleStep[] }) => {
  const { n } = useI18n();
  const step = useStep();
  return <p className="hint">{steps.map((s) => `${n(s.value)} = ${step(steps, s.value)}`).join(' · ')}</p>;
};
const marked = (marks: Mark[]) => marks.filter((m) => m.value > 0);

function Writing({ review: r, ratings, part, canDraft }: { review: ReviewDetail; ratings: ScaleStep[]; part: 'self' | 'manager'; canDraft?: boolean }) {
  const { t, n, date } = useI18n();
  const amount = useAmount();
  const message = useMessage();
  const [text, setText] = useState<ReviewText>((part === 'self' ? r.self : r.manager) ?? empty);
  const set = (change: Partial<ReviewText>) => { save.reset(); setText({ ...text, ...change }); };
  const save = useSend((send: boolean) => api.put(`/performance/reviews/${r.id}/${part}`, { text: { ...text, goals: marked(text.goals), competencies: marked(text.competencies) }, send }), (_, send) => message(t(send ? 'reviewFinished' : 'saved')));
  const draft = useSend(() => api.post<Pick<ReviewText, (typeof words)[number]>>(`/performance/reviews/${r.id}/draft`, {}), (d) => setText((now) => ({ ...now, ...d })));
  const missing = r.goals.length + r.competencies.length - marked(text.goals).length - marked(text.competencies).length;
  const waits = part === 'manager' && !r.selfAt && r.cycle.selfDue >= new Date().toLocaleDateString('sv-SE');
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate((e.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'send'); }}>
      <Card title={t(part === 'self' ? 'writeOwnReview' : 'writeManagerReview')}>
        {waits && <p className="notice">{t('selfFirst', { date: date(r.cycle.selfDue) })}</p>}
        <Scale steps={ratings} />
        {r.goals.length > 0 && <><h3>{t('goals')} ({t('percent', { n: n(r.cycle.goalWeight) })})</h3>
          <Marks steps={ratings} marks={text.goals} onChange={(goals) => set({ goals })} lines={r.goals.map((g) => ({
            of: g.key, name: g.data.title, note: <>{amount(g.actual, g.data.unit)} / {amount(g.data.target, g.data.unit)} · {t('weight')}: {t('percent', { n: n(g.data.weight) })} <Progress percent={g.progress} /></>,
          }))} /></>}
        <h3>{t('competencies')}</h3>
        <Marks steps={ratings} marks={text.competencies} onChange={(competencies) => set({ competencies })} lines={r.competencies.map((c) => ({ of: c.id, name: c.name, note: c.about }))} />
        <div className="card-head"><h3>{t('inWords')}</h3>{canDraft && <button type="button" disabled={draft.isPending} onClick={() => draft.mutate(undefined)}>{t(draft.isPending ? 'thinking' : 'suggestWords')}</button>}</div>
        {canDraft && <p className="hint">{t('reviewDraftNote')}</p>}
        <ErrorNote error={draft.error} />
        <div className="form">{words.map((w) => <div key={w} className="wide"><Field label={t(`review.${w}`)}><textarea maxLength={4000} value={text[w] ?? ''} onChange={(e) => set({ [w]: e.target.value || null })} /></Field></div>)}</div>
        <p className="hint">{t(part === 'self' ? 'ownReviewNote' : 'managerReviewNote')}{missing > 0 && ` ${t('marksMissing', { n: missing })}`}</p>
        <ErrorNote error={save.error} />
        <div className="actions end"><button value="save" disabled={save.isPending}>{t('saveDraft')}</button><button className="primary" value="send" disabled={save.isPending || missing > 0 || waits}>{t('finishReview')}</button></div>
      </Card>
    </form>
  );
}

const giverTones = { Proposed: 'wait', Asked: 'wait', Given: 'good', Declined: '' } as const;

function Givers({ review: r, ratings }: { review: ReviewDetail; ratings: ScaleStep[] }) {
  const { t, n } = useI18n();
  const step = useStep();
  const [person, setPerson] = useState<Choice | null>(null);
  const message = useMessage();
  const ask = useSend((id: string) => api.post(`/performance/reviews/${r.id}/feedback`, { employmentIds: [id] }), () => { message(t(r.isSelf ? 'saved' : 'askedNow')); setPerson(null); });
  const confirm = useSend((id: string) => api.post(`/performance/feedback/${id}/ask`, {}), () => message(t('askedNow')));
  const drop = useSend((id: string) => api.remove(`/performance/feedback/${id}`), () => message(t('removed')));
  return (
    <Card title={t('colleagueFeedback')}>
      <p className="hint">{t(r.isSelf ? 'proposeNote' : 'giversNote', { n: r.minAnswers })}{r.isSelf && r.feedbackCount > 0 && ` ${t('answersN', { n: r.feedbackCount })}`}</p>
      <ErrorNote error={ask.error ?? confirm.error ?? drop.error} />
      <ul className="requests">
        {r.givers.map((g) => (
          <li key={g.id}>
            <b>{g.name}</b><span>{t(`relation.${g.relation}`)}</span><span className={`status ${giverTones[g.state]}`}>{t(`feedback.${g.state}`)}</span>
            {r.canAsk && !r.isSelf && g.state === 'Proposed' && <button disabled={confirm.isPending} onClick={() => confirm.mutate(g.id)}>{t('ask')}</button>}
            {r.canAsk && g.state !== 'Given' && <button className="link" disabled={drop.isPending} onClick={() => drop.mutate(g.id)}>{t('remove')}</button>}
            {g.text && <div className="given">{g.text.competencies.length > 0 && <p><small>{g.text.competencies.map((m) => `${r.competencies.find((c) => c.id === m.of)?.name ?? ''}: ${n(m.value)} ${step(ratings, m.value)}`).join(' · ')}</small></p>}<Words text={g.text} /></div>}
          </li>
        ))}
      </ul>
      {r.canAsk && <div className="filters bar-above"><PersonPicker label={t(r.isSelf ? 'proposeColleague' : 'askColleague')} value={person} onChange={setPerson} /><button className="fit" disabled={!person || ask.isPending} onClick={() => ask.mutate(person!.id)}>{t(r.isSelf ? 'propose' : 'ask')}</button></div>}
    </Card>
  );
}

export function FeedbackDialog({ id, employee, onClose }: { id: string; employee: string; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const setup = useApi<PerformanceSetup>('/performance/setup');
  const [marks, setMarks] = useState<Mark[]>([]);
  const send = useSend((text: object | null) => api.put(`/performance/feedback/${id}`, { text }), () => { message(t('thanks')); onClose(); });
  const steps = setup.data?.settings.ratings ?? [];
  return (
    <FormDialog title={`${t('giveFeedback')}: ${employee}`} submit={t('send')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate({ goals: [], competencies: marked(marks), strengths: form.get('strengths'), improve: form.get('improve') })}>
      <div className="wide">
        <p className="notice">{t('feedbackPrivacy', { name: employee })}</p><Scale steps={steps} />
        <Marks steps={steps} marks={marks} onChange={setMarks} lines={(setup.data?.competencies ?? []).filter((c) => c.rules.inReviews && c.rules.isActive).map((c) => ({ of: c.id, name: c.name, note: c.about }))} />
      </div>
      {(['strengths', 'improve'] as const).map((w) => <div key={w} className="wide"><Field label={t(`review.${w}`)}><textarea name={w} maxLength={4000} /></Field></div>)}
      <button type="button" className="link" disabled={send.isPending} onClick={() => send.mutate(null)}>{t('declineFeedback')}</button>
    </FormDialog>
  );
}

function HandDialog({ review: r, onClose }: { review: ReviewDetail; onClose: () => void }) {
  const { t } = useI18n();
  const [person, setPerson] = useState<Choice | null>(r.reviewerId ? { id: r.reviewerId, name: r.reviewer! } : null);
  const save = useSave(() => api.post(`/performance/reviews/${r.id}/reopen`, { reviewerId: person!.id }), onClose);
  return (
    <FormDialog title={t(r.state === 'Written' ? 'reopenReview' : 'otherReviewer')} submit={t('send')} onClose={onClose} error={save.error} busy={save.isPending || !person} onSubmit={(form) => save.mutate(form)}>
      <PersonPicker label={t('reviewer')} value={person} onChange={setPerson} /><p className="wide hint">{t('handNote')}</p>
    </FormDialog>
  );
}
