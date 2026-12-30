import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type Cycle, type ImprovementPlan, type Me, type MyPerformance, type PerformancePeople, type PerformanceSetup, type PlanStep, type ResultsPayload, type ScaleStep } from '../api';
import { useI18n } from '../i18n';
import { Talks } from './Talks';
import { addDays, Card, Facts, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Status, Tabs, today, useDelayed, useMessage, useSave, useSend, type Choice } from '../ui';
import { CompanyGoals, MyGoals, TeamGoals, Progress } from './Goals';
import { FeedbackDialog } from './Review';

type Tab = 'mine' | 'feedback' | 'team' | 'all' | 'company' | 'improvement' | 'cycles' | 'talks';

/** The name of a step in the language of the reader. */
export function useStep() {
  const { language } = useI18n();
  return (steps: ScaleStep[], value: number) => {
    const step = steps.find((s) => s.value === value);
    return step ? (language === 'bn' && step.nameBn) || step.name : '';
  };
}

export function Performance({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const isHr = me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead');
  const cycles = useApi<Cycle[]>('/performance/cycles');
  const mine = useApi<MyPerformance>('/performance/mine', !!me.employmentId);
  const asked = mine.data?.feedback.filter((f) => f.canGive).length ?? 0;
  const all: [boolean, Tab, string][] = [
    [!!me.employmentId, 'mine', t('mine')], [!!me.employmentId, 'feedback', asked > 0 ? t('feedbackN', { n: asked }) : t('colleagueFeedback')], [me.isManager, 'team', t('myTeam')], [isHr, 'all', t('everybody')],
    [!!me.employmentId, 'talks', t('talk.title')], [true, 'company', t('companyGoals')], [true, 'improvement', t('improvementPlans')], [isHr, 'cycles', t('cycles')],
  ];
  const names = all.filter(([allowed]) => allowed).map(([, key, text]) => [key, text] as [Tab, string]);
  // A list of people opens on the first list this person has.
  const wanted = params.get('tab') === 'team' && !me.isManager ? 'all' : params.get('tab');
  const tab = names.find(([key]) => key === wanted)?.[0] ?? names[0][0];
  return (
    <Page title={t('performance')} note={t('performanceNote')}>
      <Tabs names={names} current={tab} onChange={(next) => setParams({ ...(params.get('cycle') && { cycle: params.get('cycle')! }), tab: next }, { replace: true })} />
      {tab === 'improvement' && <Improvement me={me} isHr={isHr} />}
      {tab === 'talks' && <Talks />}
      {tab === 'feedback' && <Loaded query={mine}>{(m) => <Feedback list={m.feedback} />}</Loaded>}
      {tab !== 'improvement' && tab !== 'feedback' && tab !== 'talks' && (
        <Loaded query={cycles}>{(list) => {
          const cycle = list.find((c) => c.id === params.get('cycle')) ?? list.find((c) => c.state !== 'Closed') ?? list[0];
          if (tab === 'cycles') return <Cycles list={list} current={cycle} onPick={(id) => setParams({ tab, cycle: id }, { replace: true })} />;
          if (!cycle) return <Card><p className="empty">{t('noCycles')}</p></Card>;
          return (
            <>
              <div className="filters">
                <Field label={t('cycle')}><select value={cycle.id} onChange={(e) => setParams({ tab, cycle: e.target.value }, { replace: true })}>{list.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field>
                <CycleLine cycle={cycle} />
              </div>
              {tab === 'mine' && <><Loaded query={mine}>{(m) => <MyReview cycle={cycle} mine={m} />}</Loaded><MyGoals key={cycle.id} cycle={cycle} employmentId={me.employmentId!} /></>}
              {tab === 'team' && <TeamGoals key={`goals${cycle.id}`} cycle={cycle} />}
              {(tab === 'team' || tab === 'all') && <People key={cycle.id + tab} cycle={cycle} ofTeam={tab === 'team'} />}
              {tab === 'company' && <CompanyGoals key={cycle.id} cycle={cycle} isHr={isHr} />}
            </>
          );
        }}</Loaded>
      )}
    </Page>
  );
}

function CycleLine({ cycle: c }: { cycle: Cycle }) {
  const { t, date } = useI18n();
  return <p><span className={`status ${c.state === 'Closed' ? '' : 'info'}`}>{t(`cycle.${c.state}`)}</span><br /><small>{date(c.from)} – {date(c.to)}</small></p>;
}

function MyReview({ cycle, mine }: { cycle: Cycle; mine: MyPerformance }) {
  const { t, date } = useI18n();
  const review = mine.reviews.find((r) => r.cycleId === cycle.id);
  if (!review) return null;
  const canWrite = cycle.state === 'Reviews' && !review.selfAt && review.state === 'Open';
  const isShared = review.state === 'Shared' || review.state === 'Read';
  return (
    <Card title={t('myReview')} actions={<Link className={`button ${canWrite || review.state === 'Shared' ? 'primary' : ''}`} to={`/performance/reviews/${review.id}`}>{t(canWrite ? 'writeOwnReview' : 'openReview')}</Link>}>
      <p>{canWrite ? t('ownReviewDue', { date: date(cycle.selfDue) }) : t(isShared ? 'resultReady' : cycle.state === 'Closed' ? 'noResult' : 'resultLater')}</p>
    </Card>
  );
}

function Feedback({ list }: { list: MyPerformance['feedback'] }) {
  const { t, date } = useI18n();
  const [giving, setGiving] = useState<MyPerformance['feedback'][number]>();
  return (
    <Card title={t('feedbackAsked')}>
      <p className="hint">{t('feedbackNote')}</p>
      {list.length === 0 ? <p className="empty">{t('noFeedbackAsked')}</p> : (
        <ul className="requests">
          {list.map((f) => (
            <li key={f.id}><b>{f.employee}</b><span>{f.cycle} · {t('dueBy', { date: date(f.due) })}</span><span className={`status ${f.state === 'Given' ? 'good' : ''}`}>{t(`feedback.${f.state}`)}</span>
              {f.canGive && <button onClick={() => setGiving(f)}>{t('giveFeedback')}</button>}</li>
          ))}
        </ul>
      )}
      {giving && <FeedbackDialog id={giving.id} employee={giving.employee} onClose={() => setGiving(undefined)} />}
    </Card>
  );
}

/** Where each person stands in a cycle. */
function People({ cycle, ofTeam }: { cycle: Cycle; ofTeam: boolean }) {
  const { t, n } = useI18n();
  const step = useStep();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [rating, setRating] = useState<PerformancePeople['items'][number]>();
  const setup = useApi<PerformanceSetup>('/performance/setup');
  const people = useApi<PerformancePeople>(`/performance/cycles/${cycle.id}/people?team=${ofTeam}&page=${page}&search=${encodeURIComponent(useDelayed(search))}`);
  const hasReviews = cycle.state !== 'Goals';
  const ratings = setup.data?.settings.ratings ?? [];
  return (
    <Card title={t(ofTeam ? 'myTeam' : 'everybody')} actions={<input type="search" aria-label={t('nameOrId')} placeholder={t('nameOrId')} value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} />}>
      <Loaded query={people}>{(data) => data.items.length === 0 ? <p className="empty">{t('nobodyFound')}</p> : (
        <>
          <div className="scroll">
            <table>
              <thead><tr><th>{t('employee')}</th><th>{t('goals')}</th><th>{t('progress')}</th>{hasReviews && <><th>{t('ownReview')}</th><th>{t('managerReview')}</th><th>{t('rating')}</th><th /></>}</tr></thead>
              <tbody>
                {data.items.map((p) => (
                  <tr key={p.id}>
                    <td><Link to={`/performance/goals/${cycle.id}/${p.id}`}>{p.fullName}</Link><br /><small>{p.employeeNo} · {p.position}</small></td>
                    <td><span className={`status ${p.plan === 'Agreed' ? 'good' : p.plan === 'Submitted' ? 'wait' : ''}`}>{t(p.plan ? `plan.${p.plan}` : 'plan.None')}</span>{p.goals > 0 && <><br /><small>{t('goalsN', { n: p.goals })}</small></>}</td>
                    <td>{p.progress === null ? '–' : <Progress percent={p.progress} />}</td>
                    {hasReviews && (
                      <>
                        <td>{p.reviewId ? <span className={`status ${p.selfAt ? 'good' : 'wait'}`}>{t(p.selfAt ? 'written' : 'stillOpen')}</span> : '–'}</td>
                        <td>{p.reviewId ? <><span className={`status ${p.managerAt ? 'good' : p.reviewer ? 'wait' : 'bad'}`}>{t(p.managerAt ? 'written' : p.reviewer ? 'stillOpen' : 'noReviewer')}</span>{!ofTeam && p.reviewer && <><br /><small>{p.reviewer}</small></>}</> : '–'}</td>
                        <td>{p.final === null ? '–' : <><b>{n(p.final)}</b> {step(ratings, p.final)}{p.finalNote && <><br /><small>{p.finalNote}</small></>}</>}</td>
                        <td className="row-actions">
                          {!ofTeam && cycle.state === 'Calibration' && p.review === 'Written' && p.final !== null && <button className="link" onClick={() => setRating(p)}>{t('changeRating')}</button>}
                          {p.reviewId && <Link to={`/performance/reviews/${p.reviewId}`}>{t('openReview')}</Link>}
                        </td>
                      </>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager total={data.total} size={data.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {rating && <RatingDialog reviewId={rating.reviewId!} name={rating.fullName} score={rating.score!} final={rating.final!} note={rating.finalNote} ratings={ratings} onClose={() => setRating(undefined)} />}
    </Card>
  );
}

export function RatingDialog({ reviewId, name, score, final, note, ratings, onClose }: { reviewId: string; name: string; score: number; final: number; note: string | null; ratings: ScaleStep[]; onClose: () => void }) {
  const { t, n } = useI18n();
  const step = useStep();
  const [value, setValue] = useState(final);
  const save = useSave((form) => api.put(`/performance/reviews/${reviewId}/final`, { value, note: form.get('note') }), onClose);
  return (
    <FormDialog title={`${t('changeRating')}: ${name}`} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <p className="wide">{t('workedOut', { score: n(score) })}</p>
      <Field label={t('rating')}><select value={value} onChange={(e) => setValue(Number(e.target.value))}>{ratings.map((r) => <option key={r.value} value={r.value}>{n(r.value)} · {step(ratings, r.value)}</option>)}</select></Field>
      <div className="wide"><Field label={t('reason')}><textarea name="note" maxLength={1000} required={value !== Math.floor(score + 0.5)} defaultValue={note ?? ''} /></Field></div>
      <p className="wide hint">{t('ratingNote')}</p>
    </FormDialog>
  );
}

function Cycles({ list, current: c, onPick }: { list: Cycle[]; current?: Cycle; onPick: (id: string) => void }) {
  const { t, date, n } = useI18n();
  const message = useMessage();
  const [editing, setEditing] = useState<Cycle | 'new'>();
  const [sure, setSure] = useState<'reviews' | 'calibrate' | 'submit'>();
  const move = useSend((what: string) => api.post<{ added?: number }>(`/performance/cycles/${c!.id}/${what}`, {}), (result, what) => {
    message(what === 'reviews' ? t('reviewsAdded', { n: result.added ?? 0 }) : t(what === 'submit' ? 'sent' : 'saved'));
    setSure(undefined);
  });
  const isBack = c?.state === 'Submitted' && c.requestStatus !== 'Pending';
  return (
    <>
      <Card title={t('cycles')} actions={<button className={list.length === 0 ? 'primary' : undefined} onClick={() => setEditing('new')}>{t('newCycle')}</button>}>
        {list.length === 0 ? <p className="empty">{t('cycleNote')}</p> : (
          <div className="scroll">
            <table>
              <thead><tr><th>{t('cycle')}</th><th>{t('from')}</th><th>{t('to')}</th><th>{t('ownReviewUntil')}</th><th>{t('managerReviewUntil')}</th><th className="num">{t('goalWeight')}</th><th>{t('state')}</th><th /></tr></thead>
              <tbody>
                {list.map((x) => (
                  <tr key={x.id} aria-current={x.id === c?.id || undefined}>
                    <td><button className="link" onClick={() => onPick(x.id)}>{x.name}</button></td><td>{date(x.from)}</td><td>{date(x.to)}</td><td>{date(x.selfDue)}</td><td>{date(x.managerDue)}</td><td className="num">{t('percent', { n: n(x.goalWeight) })}</td>
                    <td><span className={`status ${x.state === 'Closed' ? '' : 'info'}`}>{t(`cycle.${x.state}`)}</span></td>
                    <td className="row-actions">{x.state !== 'Closed' && x.state !== 'Submitted' && <button className="link" onClick={() => setEditing(x)}>{t('edit')}</button>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Card>
      {c && (
        <Card title={c.name} actions={<>
          {c.state === 'Goals' && <button className="primary" onClick={() => setSure('reviews')}>{t('beginReviews')}</button>}
          {c.state === 'Reviews' && <><button onClick={() => setSure('reviews')}>{t('addMissingPeople')}</button><button className="primary" onClick={() => setSure('calibrate')}>{t('beginCalibration')}</button></>}
          {isBack && <button className="primary" onClick={() => setSure('calibrate')}>{t('calibrateAgain')}</button>}
          {c.state === 'Calibration' && <button className="primary" onClick={() => setSure('submit')}>{t('sendResults')}</button>}
          {c.state !== 'Goals' && <button onClick={() => download(`/performance/cycles/${c.id}/results.xlsx`, `${c.name}.xlsx`)}>{t('excel')}</button>}
        </>}>
          <ol className="wizard">{(['Goals', 'Reviews', 'Calibration', 'Submitted', 'Closed'] as const).map((s, i, all) => <li key={s} aria-current={s === c.state ? 'step' : undefined} className={i < all.indexOf(c.state) ? 'done' : undefined}>{t(`cycle.${s}`)}</li>)}</ol>
          <p className="hint">{t(`cycleNote.${c.state}`)}</p>
          {c.requestId && <p>{t('approvals')}: <Link to={`/approvals/${c.requestId}`}>{t('seeApproval')}</Link> {c.requestStatus && <Status value={c.requestStatus} />}</p>}
          {c.state !== 'Goals' && <Summary id={c.id} />}
        </Card>
      )}
      {editing && <CycleDialog cycle={editing === 'new' ? undefined : editing} onClose={() => setEditing(undefined)} />}
      {sure && (
        <FormDialog title={t(sure === 'reviews' ? (c!.state === 'Goals' ? 'beginReviews' : 'addMissingPeople') : sure === 'calibrate' ? 'beginCalibration' : 'sendResults')} submit={t('go')} onClose={() => { setSure(undefined); move.reset(); }} error={move.error} busy={move.isPending} onSubmit={() => move.mutate(sure)}>
          <p className="wide">{t(sure === 'reviews' ? 'beginReviewsNote' : sure === 'calibrate' ? 'beginCalibrationNote' : 'sendResultsNote')}</p>
        </FormDialog>
      )}
    </>
  );
}

function Summary({ id }: { id: string }) {
  const summary = useApi<ResultsPayload>(`/performance/cycles/${id}/summary`);
  return <Loaded query={summary}>{(s) => <Results results={s} />}</Loaded>;
}

/** How the ratings are spread. Also what the approver of the results sees. */
export function Results({ results: r }: { results: ResultsPayload }) {
  const { t, n } = useI18n();
  const step = useStep();
  const most = Math.max(1, ...r.ratings.map((x) => x.people));
  return (
    <>
      <div className="kpis sums"><div><span>{t('reviewsDone')}</span><strong>{n(r.people)}</strong></div><div><span>{t('reviewsMissing')}</span><strong>{n(r.withoutReview)}</strong></div><div><span>{t('ratingsChanged')}</span><strong>{n(r.changed)}</strong></div></div>
      {r.people > 0 && (
        <div className="columns">
          <div>
            <h3>{t('ratingSpread')}</h3>
            <ul className="bars wide-names">{[...r.ratings].reverse().map((x) => <li key={x.value}><span>{n(x.value)} · {step(r.ratings, x.value)}</span><i style={{ inlineSize: `${(x.people / most) * 100}%` }} /><b>{t('peopleN', { n: x.people })}</b></li>)}</ul>
          </div>
          <div>
            <h3>{t('averageByDepartment')}</h3>
            <div className="scroll capped"><table><thead><tr><th>{t('department')}</th><th className="num">{t('peopleCount')}</th><th className="num">{t('average')}</th></tr></thead>
              <tbody>{r.departments.map((d) => <tr key={d.department}><td>{d.department}</td><td className="num">{n(d.people)}</td><td className="num">{n(d.average)}</td></tr>)}</tbody></table></div>
          </div>
        </div>
      )}
    </>
  );
}

function CycleDialog({ cycle: c, onClose }: { cycle?: Cycle; onClose: () => void }) {
  const { t } = useI18n();
  const year = today().slice(0, 4);
  const save = useSave((form) => {
    const body = { ...Object.fromEntries(form), goalWeight: c && c.state !== 'Goals' ? c.goalWeight : Number(form.get('goalWeight')) };
    return c ? api.put(`/performance/cycles/${c.id}`, body) : api.post('/performance/cycles', body);
  }, onClose);
  return (
    <FormDialog title={t(c ? 'cycle' : 'newCycle')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <div className="wide"><Field label={t('name')}><input name="name" required maxLength={200} defaultValue={c?.name ?? year} /></Field></div>
      <Field label={t('from')}><input name="from" type="date" required defaultValue={c?.from ?? `${year}-01-01`} /></Field>
      <Field label={t('to')}><input name="to" type="date" required defaultValue={c?.to ?? `${year}-12-31`} /></Field>
      <Field label={t('ownReviewUntil')}><input name="selfDue" type="date" required defaultValue={c?.selfDue ?? addDays(`${year}-12-31`, 15)} /></Field>
      <Field label={t('managerReviewUntil')}><input name="managerDue" type="date" required defaultValue={c?.managerDue ?? addDays(`${year}-12-31`, 31)} /></Field>
      <Field label={t('goalWeight')}><input name="goalWeight" type="number" min={0} max={100} required disabled={c && c.state !== 'Goals'} defaultValue={c?.goalWeight ?? 70} /></Field>
      <p className="wide hint">{t('goalWeightNote')}</p>
    </FormDialog>
  );
}

const planTones = { Running: 'info', Reached: 'good', NotReached: 'bad', Cancelled: '' } as const;

function Improvement({ me, isHr }: { me: Me; isHr: boolean }) {
  const { t, date } = useI18n();
  const [params, setParams] = useSearchParams();
  const plans = useApi<ImprovementPlan[]>('/performance/improvement');
  const [open, setOpen] = useState<string>();
  const [adding, setAdding] = useState(false);
  const canLead = isHr || me.isManager;
  const shown = plans.data?.find((p) => p.id === open);
  const editing = plans.data?.find((p) => p.id === params.get('edit'));
  return (
    <Card title={t('improvementPlans')} actions={canLead && <button onClick={() => setAdding(true)}>{t('newPlan')}</button>}>
      <p className="hint">{t('improvementNote')}</p>
      <Loaded query={plans}>{(list) => list.length === 0 ? <p className="empty">{t('noPlans')}</p> : (
        <ul className="requests">
          {list.map((p) => (
            <li key={p.id}><button className="link" onClick={() => setOpen(p.id)}>{p.employee}</button><span>{date(p.from)} – {date(p.to)} · {t('stepsDone', { done: p.steps.filter((s) => s.doneOn).length, n: p.steps.length })}</span><PlanStatus value={p.status} /></li>
          ))}
        </ul>
      )}</Loaded>
      {shown && <PlanWindow plan={shown} canLead={canLead && !shown.isMine} onClose={() => setOpen(undefined)} />}
      {(adding || editing) && <PlanDialog key={editing?.id} plan={editing} own={isHr} onClose={() => { setAdding(false); setParams({ tab: 'improvement' }, { replace: true }); }} />}
    </Card>
  );
}

export function PlanStatus({ value }: { value: ImprovementPlan['status'] }) {
  const { t } = useI18n();
  return value in planTones ? <span className={`status ${planTones[value as keyof typeof planTones]}`}>{t(`improvement.${value as keyof typeof planTones}`)}</span> : <Status value={value as 'Pending'} />;
}

export function PlanSteps({ steps }: { steps: PlanStep[] }) {
  const { t, date } = useI18n();
  return (
    <div className="scroll"><table><thead><tr><th>{t('whatMustChange')}</th><th>{t('howMeasured')}</th><th>{t('dueOn')}</th></tr></thead>
      <tbody>{steps.map((s, i) => <tr key={i}><td>{s.what}</td><td>{s.measure}</td><td className="nowrap">{date(s.due)}</td></tr>)}</tbody></table></div>
  );
}

function PlanWindow({ plan: p, canLead, onClose }: { plan: ImprovementPlan; canLead: boolean; onClose: () => void }) {
  const { t, date } = useI18n();
  const [what, setWhat] = useState<'talks' | 'close'>();
  const [isReached, setIsReached] = useState('');
  const save = useSave((form) => api.post(`/performance/improvement/${p.id}/${what}`, what === 'talks' ? { text: form.get('text') } : { isReached: isReached === 'yes', outcome: form.get('text') }), () => setWhat(undefined));
  const mark = useSend(({ index, isDone }: { index: number; isDone: boolean }) => api.put(`/performance/improvement/${p.id}/steps/${index}`, { isDone }));
  const canChange = canLead && p.status === 'Running';
  return (
    <FormDialog title={`${t('improvementPlan')}: ${p.employee}`} submit={what && t('save')} onClose={() => (what ? setWhat(undefined) : onClose())} error={save.error ?? mark.error} busy={save.isPending} onSubmit={(form) => what && save.mutate(form)}>
      {!what && (
        <div className="wide">
          <Facts items={[[t('state'), <PlanStatus value={p.status} />], [t('from'), date(p.from)], [t('to'), date(p.to)]]} />
          <h3>{t('reason')}</h3><p className="long">{p.reason}</p>
          {p.support && <><h3>{t('ourHelp')}</h3><p className="long">{p.support}</p></>}
          <h3>{t('whatMustChange')}</h3>
          <ul className="requests tasks">{p.steps.map((s, i) => (
            <li key={i}><label><input type="checkbox" checked={!!s.doneOn} disabled={!canChange || mark.isPending} onChange={(e) => mark.mutate({ index: i, isDone: e.target.checked })} /><span>{s.what}</span></label><span>{s.measure}</span><span className={`status ${s.doneOn ? 'good' : s.due < today() ? 'bad' : ''}`}>{s.doneOn ? t('doneOn', { date: date(s.doneOn) }) : date(s.due)}</span></li>
          ))}</ul>
          {p.talks.length > 0 && <><h3>{t('talks')}</h3><ul className="requests">{p.talks.map((x, i) => <li key={i}><span>{date(x.on)} · {x.byName}</span><q>{x.text}</q></li>)}</ul></>}
          {p.outcome && <><h3>{t('outcome')}</h3><p className="long">{p.outcome}</p></>}
          {canChange && <div className="actions end"><button type="button" onClick={() => setWhat('talks')}>{t('noteTalk')}</button><button type="button" onClick={() => setWhat('close')}>{t('closePlan')}</button></div>}
        </div>
      )}
      {what === 'close' && <Field label={t('outcome')}><select required value={isReached} onChange={(e) => setIsReached(e.target.value)}><option value="">{t('choose')}</option><option value="yes">{t('improvement.Reached')}</option><option value="no">{t('improvement.NotReached')}</option></select></Field>}
      {what && <div className="wide"><Field label={t(what === 'talks' ? 'whatWasSaid' : 'reason')}><textarea name="text" required maxLength={2000} /></Field>{what === 'close' && <p className="hint">{t('closePlanNote')}</p>}</div>}
    </FormDialog>
  );
}

function PlanDialog({ plan, own, onClose }: { plan?: ImprovementPlan; own: boolean; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const [person, setPerson] = useState<Choice | null>(plan ? { id: plan.employmentId, name: plan.employee } : null);
  const [steps, setSteps] = useState<{ what: string; measure: string; due: string }[]>(plan?.steps ?? [{ what: '', measure: '', due: '' }]);
  const set = (index: number, part: object) => setSteps(steps.map((s, i) => (i === index ? { ...s, ...part } : s)));
  const send = useSend((form: FormData) => {
    const body = { ...Object.fromEntries(form), employmentId: person!.id, steps };
    return plan ? api.put(`/performance/improvement/${plan.id}`, body) : api.post('/performance/improvement', body);
  }, () => { message(t('sent')); onClose(); });
  return (
    <FormDialog title={t(plan ? 'improvementPlan' : 'newPlan')} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending || !person} onSubmit={(form) => send.mutate(form)}>
      <div className="wide"><PersonPicker label={t('employee')} own value={person} onChange={setPerson} disabled={!!plan} />{!own && <p className="hint">{t('onlyOwnTeam')}</p>}</div>
      <Field label={t('from')}><input name="from" type="date" required defaultValue={plan?.from ?? today()} /></Field>
      <Field label={t('to')}><input name="to" type="date" required defaultValue={plan?.to ?? addDays(today(), 90)} /></Field>
      <div className="wide"><Field label={t('reason')}><textarea name="reason" required maxLength={4000} defaultValue={plan?.reason} /></Field></div>
      <div className="wide"><Field label={t('ourHelp')}><textarea name="support" maxLength={4000} defaultValue={plan?.support ?? ''} /></Field></div>
      <div className="wide">
        {steps.map((s, i) => (
          <div key={i} className="line">
            <div className="form"><Field label={t('whatMustChange')}><input required maxLength={500} value={s.what} onChange={(e) => set(i, { what: e.target.value })} /></Field>
              <Field label={t('howMeasured')}><input required maxLength={500} value={s.measure} onChange={(e) => set(i, { measure: e.target.value })} /></Field>
              <Field label={t('dueOn')}><input type="date" required value={s.due} onChange={(e) => set(i, { due: e.target.value })} /></Field></div>
            {steps.length > 1 && <button type="button" className="link" onClick={() => setSteps(steps.filter((_, k) => k !== i))}>{t('remove')}</button>}
          </div>
        ))}
        <button type="button" className="link" onClick={() => setSteps([...steps, { what: '', measure: '', due: '' }])}>{t('addStep')}</button>
      </div>
    </FormDialog>
  );
}
