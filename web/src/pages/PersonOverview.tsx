import { type ReactNode } from 'react';
import { type UseQueryResult } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useApi, type AttendanceMonth, type DisciplineList, type Employee, type EmployeeDocument, type EmployeeTraining, type HeldThing, type LeaveBalance, type PerformanceSetup, type PersonPay, type PersonPerformance, type SkillProfile, type TaskRow } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, Facts, Loaded, today, useMoney } from '../ui';
import { CaseState } from './Compliance';
import { Progress } from './Goals';
import { useDays } from './Leave';
import { PlanStatus, useStep } from './Performance';

const isOver = (state: string) => state === 'Final' || state === 'Dropped';
type Figure = [name: string, value: ReactNode, tone?: 'bad' | 'words' | false];

function Figures({ items }: { items: Figure[] }) {
  return <dl className="figures">{items.map(([name, value, tone]) => <div key={name}><dt>{name}</dt><dd className={tone || undefined}>{value}</dd></div>)}</dl>;
}

/** One part of the page in short. The link opens its tab. */
function Glimpse<T>({ title, tab, query, children }: { title: string; tab: string; query: UseQueryResult<T>; children: (data: T) => ReactNode }) {
  const { t } = useI18n();
  return <Card title={title} actions={<Link to={`?tab=${tab}`} replace aria-label={`${t('seeAll')}: ${title}`}>{t('seeAll')}</Link>}><Loaded query={query}>{children}</Loaded></Card>;
}

/** Everything about one person at a glance. A part shows only to whoever may open its tab. */
export function PersonOverview({ employee: e, tabs }: { employee: Employee; tabs: string[] }) {
  const { t, date, label } = useI18n();
  // Leave, attendance and the like answer only for people who work here today.
  const works = e.status !== 'NotStarted' && e.status !== 'Left';
  const has = (tab: string) => tabs.includes(tab);
  const day = today();
  const contract = e.contracts.find((c) => c.from <= day && (!c.until || c.until >= day)) ?? e.contracts[0];
  const steps = [
    ...e.history.map((a) => ({ on: a.effectiveFrom, what: t(a.event), more: `${a.position} · ${a.department}` })),
    ...e.events.map((x) => ({ on: x.date, what: t(x.event), more: label(`reason.${x.reasonCode}`, x.reasonCode) })),
  ].sort((a, b) => b.on.localeCompare(a.on)).slice(0, 4);
  return (
    <div className="columns glance">
      {works && has('attendance') && <Attendance id={e.id} />}
      {works && has('leave') && <LeaveLeft id={e.id} />}
      {e.status !== 'NotStarted' && has('performance') && <Performance id={e.id} />}
      {works && has('skills') && <Skills id={e.id} />}
      {works && has('training') && <Trainings id={e.id} />}
      {works && has('pay') && <Salary id={e.id} />}
      <Card title={t('p360.employment')} actions={<Link to="?tab=job" replace aria-label={`${t('seeAll')}: ${t('p360.employment')}`}>{t('seeAll')}</Link>}>
        <Facts items={[
          [t('p360.contract'), contract && `${t(contract.type)}, ${contract.until ? t('until', { date: date(contract.until) }) : t('noEnd')}`],
          e.confirmedOn ? [t('confirmedOn'), date(e.confirmedOn)] : [t('probationUntil'), e.probationUntil && date(e.probationUntil)],
          [t('wd.retiresOn'), e.retiresOn && date(e.retiresOn)],
        ]} />
      </Card>
      {has('assets') && <Assets id={e.id} />}
      {has('documents') && <Documents id={e.id} />}
      {has('tasks') && <Tasks id={e.id} />}
      {has('cases') && <Cases id={e.id} />}
      <Card title={t('p360.lastSteps')} actions={<Link to="?tab=history" replace aria-label={`${t('seeAll')}: ${t('p360.lastSteps')}`}>{t('seeAll')}</Link>}>
        <ul className="requests">{steps.map((s, i) => <li key={i}><b>{s.what}</b><span>{date(s.on)} · {s.more}</span></li>)}</ul>
      </Card>
    </div>
  );
}

function Attendance({ id }: { id: string }) {
  const { t, n } = useI18n();
  const query = useApi<AttendanceMonth>(`/attendance/days?employmentId=${id}&month=${today().slice(0, 7)}-01`);
  return <Glimpse title={t('glance.thisMonth')} tab="attendance" query={query}>{({ totals: x }) => <Figures items={[
    [t('Present'), n(x.present)], [t('late'), n(x.late)], [t('Absent'), n(x.absent), x.absent > 0 && 'bad'], [t('paidLeave'), n(x.paidLeave)], [t('MissingPunch'), n(x.missingPunch), x.missingPunch > 0 && 'bad'],
  ]} />}</Glimpse>;
}

function LeaveLeft({ id }: { id: string }) {
  const { t } = useI18n();
  const days = useDays();
  const query = useApi<LeaveBalance[]>(`/leave/balances?employmentId=${id}`);
  return <Glimpse title={t('glance.leaveLeft')} tab="leave" query={query}>{(all) => {
    const limited = all.filter((b) => b.isLimited);
    return limited.length === 0 ? <p className="empty">{t('p360.noLeave')}</p> : <Figures items={limited.slice(0, 5).map((b) => [b.name, days(b.balance), 'words'])} />;
  }}</Glimpse>;
}

function Performance({ id }: { id: string }) {
  const { t, n } = useI18n();
  const step = useStep();
  const setup = useApi<PerformanceSetup>('/performance/setup');
  const query = useApi<PersonPerformance>(`/performance/people/${id}`);
  return <Glimpse title={t('performance')} tab="performance" query={query}>{(p) => {
    const [rated, now, plan] = [p.cycles.find((c) => c.final !== null), p.cycles.find((c) => c.progress !== null), p.improvement.find((x) => x.status === 'Running')];
    if (!rated && !now && !plan) return <p className="empty">{t('p360.noPerformance')}</p>;
    return (
      <Facts items={[
        [t('p360.lastRating'), rated && <><b>{n(rated.final!)}</b> {step(setup.data?.settings.ratings ?? [], rated.final!)} <small>· {rated.name}</small></>],
        [t('goals'), now && <><Progress percent={now.progress!} /> <small>· {now.name}</small></>],
        ...(plan ? [[t('improvementPlan'), <PlanStatus value={plan.status} />] as [string, ReactNode]] : []),
      ]} />
    );
  }}</Glimpse>;
}

function Skills({ id }: { id: string }) {
  const { t, n } = useI18n();
  const query = useApi<SkillProfile>(`/skills/people/${id}`);
  return <Glimpse title={t('skills')} tab="skills" query={query}>{(p) => {
    const needed = p.skills.filter((s) => s.need !== null);
    const missing = needed.filter((s) => (s.level ?? 0) < s.need!);
    if (needed.length === 0) return <p className="empty">{t('noSkills')}</p>;
    return <><Figures items={[[t('needed'), n(needed.length)], [t('fits'), n(needed.length - missing.length)], [t('p360.missing'), n(missing.length), missing.length > 0 && 'bad']]} />{missing.length > 0 && <p className="hint">{missing.slice(0, 3).map((s) => s.name).join(', ')}</p>}</>;
  }}</Glimpse>;
}

function Trainings({ id }: { id: string }) {
  const { t, n } = useI18n();
  const query = useApi<EmployeeTraining[]>(`/training/employees/${id}`);
  return <Glimpse title={t('training')} tab="training" query={query}>{(all) => {
    const [open, late] = [all.filter((x) => x.state === 'Open').length, all.filter((x) => x.isLate).length];
    return <Figures items={[[t('p360.open'), n(open)], [t('late'), n(late), late > 0 && 'bad'], [t('lms.finished'), n(all.length - open)], [t('p360.certificates'), n(all.filter((x) => x.certificate === 'Valid').length)]]} />;
  }}</Glimpse>;
}

function Salary({ id }: { id: string }) {
  const { t, date } = useI18n();
  const money = useMoney();
  const query = useApi<PersonPay>(`/payroll/people/${id}`);
  return <Glimpse title={t('salary')} tab="pay" query={query}>{({ salaries }) => {
    const now = salaries.find((s) => s.from <= today()) ?? salaries[0];
    return now ? <><Figures items={[[t('gross'), money(now.gross)]]} /><p className="hint">{t('sinceDate', { date: date(now.from) })}</p></> : <p className="empty">{t('noSalaryYet')}</p>;
  }}</Glimpse>;
}

function Assets({ id }: { id: string }) {
  const { t, n } = useI18n();
  const query = useApi<{ things: HeldThing[] }>(`/assets/employees/${id}`);
  return <Glimpse title={t('asset.things')} tab="assets" query={query}>{({ things }) => {
    const held = things.filter((x) => !x.isReturned);
    const late = held.filter((x) => x.dueBack && x.dueBack < today()).length;
    return held.length === 0 ? <p className="empty">{t('asset.nothing')}</p>
      : <><Figures items={[[t('p360.held'), n(held.length)], [t('p360.backLate'), n(late), late > 0 && 'bad']]} /><p className="hint">{held.slice(0, 3).map((x) => x.name).join(', ')}</p></>;
  }}</Glimpse>;
}

function Documents({ id }: { id: string }) {
  const { t, n } = useI18n();
  const query = useApi<EmployeeDocument[]>(`/employees/${id}/documents`);
  return <Glimpse title={t('documents')} tab="documents" query={query}>{(all) => {
    const [day, soon] = [today(), addDays(today(), 60)];
    const over = all.filter((d) => d.expiresOn && d.expiresOn < day).length;
    return <Figures items={[[t('p360.stored'), n(all.length)], [t('p360.expired'), n(over), over > 0 && 'bad'], [t('p360.expiring'), n(all.filter((d) => d.expiresOn && d.expiresOn >= day && d.expiresOn <= soon).length)]]} />;
  }}</Glimpse>;
}

function Tasks({ id }: { id: string }) {
  const { t, n } = useI18n();
  const query = useApi<TaskRow[]>(`/employees/${id}/tasks`);
  return <Glimpse title={t('tasks')} tab="tasks" query={query}>{(all) => {
    const open = all.filter((x) => !x.doneAt);
    const late = open.filter((x) => x.dueOn < today()).length;
    return <Figures items={[[t('p360.open'), n(open.length)], [t('late'), n(late), late > 0 && 'bad'], [t('p360.done'), n(all.length - open.length)]]} />;
  }}</Glimpse>;
}

const casesOf = (id: string) => `/compliance/cases?employmentId=${id}`;

function Cases({ id }: { id: string }) {
  const { t, n } = useI18n();
  const query = useApi<DisciplineList>(casesOf(id));
  return <Glimpse title={t('p360.cases')} tab="cases" query={query}>{({ items }) => {
    const [open, counting] = [items.filter((c) => !isOver(c.state)).length, items.filter((c) => c.countsUntil && c.countsUntil >= today()).length];
    return <Figures items={[[t('p360.open'), n(open), open > 0 && 'bad'], [t('p360.counting'), n(counting), counting > 0 && 'bad'], [t('total'), n(items.length)]]} />;
  }}</Glimpse>;
}

/** The tab with every cycle: goals, the rating, and plans to improve. */
export function PersonPerformanceTab({ id }: { id: string }) {
  const { t, n, date } = useI18n();
  const step = useStep();
  const setup = useApi<PerformanceSetup>('/performance/setup');
  const query = useApi<PersonPerformance>(`/performance/people/${id}`);
  const ratings = setup.data?.settings.ratings ?? [];
  return (
    <Loaded query={query}>{(p) => (
      <>
        {p.cycles.length === 0 && <Card title={t('performance')}><p className="empty">{t('p360.noPerformance')}</p></Card>}
        {p.cycles.map((c) => (
          <Card key={c.id} title={c.name} actions={<>
            {p.isEmployed && <Link className="button" to={`/performance/goals/${c.id}/${id}`}>{t('p360.openGoals')}</Link>}
            {c.reviewId && <Link className="button" to={`/performance/reviews/${c.reviewId}`}>{t('openReview')}</Link>}
          </>}>
            <Facts items={[
              [t('cycle'), <><span className={`status ${c.state === 'Closed' ? '' : 'info'}`}>{t(`cycle.${c.state}`)}</span> <small>{date(c.from)} – {date(c.to)}</small></>],
              [t('goals'), c.progress === null ? t(c.plan ? `plan.${c.plan}` : 'plan.None') : <Progress percent={c.progress} />],
              [t('rating'), c.final !== null && <><b>{n(c.final)}</b> {step(ratings, c.final)}{c.finalNote && <><br /><small>{c.finalNote}</small></>}</>],
              ...(c.review ? [
                [t('ownReview'), <span className={`status ${c.selfAt ? 'good' : 'wait'}`}>{t(c.selfAt ? 'written' : 'stillOpen')}</span>],
                // Whether the manager is ready is not told to the person, as on the review.
                ...(p.isSelf ? [] : [[t('managerReview'), <span className={`status ${c.review === 'Open' ? 'wait' : 'good'}`}>{t(c.review === 'Open' ? 'stillOpen' : 'written')}</span>]]),
                [t('reviewer'), c.reviewer ?? t('noReviewer')],
              ] as [string, ReactNode][] : []),
            ]} />
            {c.goals.length > 0 && (
              <div className="scroll gap-above"><table>
                <thead><tr><th>{t('goal')}</th><th className="num">{t('weight')}</th><th>{t('dueOn')}</th><th>{t('progress')}</th></tr></thead>
                <tbody>{c.goals.map((g) => (
                  <tr key={g.id}><td>{g.title}</td><td className="num">{t('percent', { n: n(g.weight) })}</td><td className="nowrap">{date(g.due)}</td>
                    <td><Progress percent={g.progress} /> {g.health && <span className={`status ${g.health === 'OnTrack' ? 'good' : g.health === 'AtRisk' ? 'wait' : 'bad'}`}>{t(`goal.health.${g.health}`)}</span>}</td></tr>
                ))}</tbody>
              </table></div>
            )}
          </Card>
        ))}
        {p.improvement.length > 0 && (
          <Card title={t('improvementPlans')} actions={p.isEmployed && <Link to="/performance?tab=improvement">{t('seeAll')}</Link>}>
            <ul className="requests">{p.improvement.map((x) => <li key={x.id}><b>{x.reason}</b><span>{date(x.from)} – {date(x.to)} · {t('stepsDone', { done: n(x.done), n: x.steps })}</span><PlanStatus value={x.status} /></li>)}</ul>
          </Card>
        )}
      </>
    )}</Loaded>
  );
}

/** The disciplinary cases of one person. Only the head of HR and those who handle cases get here. */
export function PersonCases({ id }: { id: string }) {
  const { t, date } = useI18n();
  const query = useApi<DisciplineList>(casesOf(id));
  return (
    <Card title={t('p360.cases')}>
      <p className="hint">{t('comp.casesNote')}</p>
      <Loaded query={query}>{({ items }) => items.length === 0 ? <p className="empty">{t('comp.noCases')}</p> : (
        <div className="scroll"><table><thead><tr><th>{t('number')}</th><th>{t('date')}</th><th>{t('state')}</th><th>{t('comp.outcome')}</th></tr></thead>
          <tbody>{items.map((c) => (
            <tr key={c.id}><td className="nowrap"><Link to={`/compliance/cases/${c.id}`}>{c.number}</Link></td><td>{date(c.on)}</td><td><CaseState value={c.state} /> {c.isLate && <span className="status bad">{t('comp.noAnswerCame')}</span>}</td>
              <td>{c.outcome ? t(`comp.outcome.${c.outcome}`) : '–'}{c.countsUntil && <><br /><small>{t('comp.countsUntil', { date: date(c.countsUntil) })}</small></>}</td></tr>
          ))}</tbody></table></div>
      )}</Loaded>
    </Card>
  );
}
