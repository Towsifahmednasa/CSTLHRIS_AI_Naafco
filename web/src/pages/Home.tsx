import { Link } from 'react-router-dom';
import { groups as sectionGroups, type Section } from '../App';
import { isHrIn, useApi, type AnalyticsView, type AttendanceDay, type MyTraining, type PayslipRow, type Board, type DayStatus, type LeaveBalance, type Matters, type EmployeePage, type Holders, type Me, type Position, type RequestRow, type RequisitionRow } from '../api';
import { useI18n } from '../i18n';
import { Icon, iconOf } from '../icons';
import { useKept } from '../Shell';
import { Card, Page, today, useMoney } from '../ui';
import { useDays } from './Leave';
import { MonthChart } from '../chart';
import { DueMark, useMatterText } from './Matters';
import { DueStatus, Progress } from './Training';

export function Home({ me, sections }: { me: Me; sections: Section[] }) {
  const { t, n } = useI18n();
  const [liked, setLiked] = useKept<string[]>('likedTiles', []);
  const shows = (path: string) => sections.some((s) => s.path === path);
  const inbox = useApi<RequestRow[]>('/approvals/inbox');
  const matters = useApi<Matters>('/matters?days=7');
  const people = useApi<EmployeePage>('/employees?pageSize=1', shows('/employees'));
  const positions = useApi<Position[]>('/organization/positions', shows('/organisation'));
  const holders = useApi<Holders[]>('/position-holders', shows('/organisation'));
  const requisitions = useApi<RequisitionRow[]>('/recruitment/requisitions', shows('/recruitment'));
  const figures: Record<string, number | undefined> = {
    '/approvals': inbox.data?.length,
    '/matters': matters.data?.total,
    '/employees': people.data?.total,
    '/recruitment': requisitions.data?.reduce((sum, r) => sum + r.candidates, 0),
    '/organisation': positions.data && holders.data && vacancies(positions.data, holders.data),
  };
  const groups = sectionGroups
    .map((group) => ({ group, tiles: sections.filter((s) => s.group === group) })).filter((g) => g.tiles.length > 0);
  const tile = (s: Section) => {
    const isLiked = liked.includes(s.path);
    return (
      <div key={s.path} className="tile">
        <Link to={s.path}>
          <Icon name={iconOf(s.path)} size={26} />
          <b>{t(s.text)}</b>
          <span>{t(s.note)}</span>
          {figures[s.path] !== undefined && <strong>{n(figures[s.path]!)}</strong>}
        </Link>
        <button className={`plain like${isLiked ? ' on' : ''}`} aria-pressed={isLiked} aria-label={t('likeTile', { name: t(s.text) })} title={t('likeTile', { name: t(s.text) })}
          onClick={() => setLiked(isLiked ? liked.filter((p) => p !== s.path) : [...liked, s.path])}><Icon name="star" size={18} /></button>
      </div>
    );
  };
  const favourites = liked.flatMap((path) => sections.filter((s) => s.path === path));
  return (
    <Page title={t('welcome', { name: me.displayName })} note={inbox.data && t('decisionsWaiting', { n: inbox.data.length })}>
      <Today me={me} shows={shows} />
      {favourites.length > 0 && <section className="tile-group"><h2>{t('favourites')}</h2><div className="tiles">{favourites.map(tile)}</div></section>}
      {groups.map(({ group, tiles }) => (
        <section key={group} className="tile-group">
          <h2>{t(group)}</h2>
          <div className="tiles">{tiles.map(tile)}</div>
        </section>
      ))}
      {shows('/analytics') && <Insights />}
    </Page>
  );
}

/** The day at a glance: what is late, the caller's own day and leave, and for managers and HR who is here. */
function Today({ me, shows }: { me: Me; shows: (path: string) => boolean }) {
  const { t, n, clock, month, date } = useI18n();
  const money = useMoney();
  const days = useDays();
  const text = useMatterText();
  const own = !!me.employmentId;
  const matters = useApi<Matters>('/matters?days=7');
  const day = useApi<{ day: AttendanceDay | null }>('/attendance/today', own && shows('/attendance'));
  const leave = useApi<LeaveBalance[]>('/leave/balances', own && shows('/leave'));
  const slips = useApi<PayslipRow[]>('/payroll/payslips', own && shows('/pay'));
  const training = useApi<MyTraining[]>('/training/mine', own && shows('/training'));
  const [slip, learning] = [slips.data?.[0], training.data?.filter((x) => x.state === 'Open') ?? []];
  const board = useApi<Board>(`/attendance/board?date=${today()}`, shows('/attendance') && (me.isManager || isHrIn(me, 'attendance')));
  const at = (...states: DayStatus[]) => board.data!.counts.filter((c) => states.includes(c.status)).reduce((sum, c) => sum + c.count, 0);
  const limited = leave.data?.filter((b) => b.isLimited) ?? [];
  return (
    <div className="columns glance">
      <Card title={t('matters')} actions={<Link to="/matters">{t('seeAll')}</Link>}>
        {matters.data && (matters.data.items.length === 0 ? <p className="empty">{t('matter.none')}</p> : (
          <ul className="requests">{matters.data.items.slice(0, 5).map((m, i) => <li key={i}><Link to={m.link}>{text(m)}</Link><DueMark due={m.due} today={matters.data.today} /></li>)}</ul>
        ))}
      </Card>
      {board.data?.isStarted && (
        <Card title={t(isHrIn(me, 'attendance') ? 'glance.everybody' : 'glance.team')} actions={<Link to="/attendance">{t('seeAll')}</Link>}>
          <dl className="figures">{([['Present', at('Present', 'MissingPunch', 'Working')], ['OnLeave', at('OnLeave')], ['Absent', at('Absent')], ['Upcoming', at('Upcoming')]] as const).map(([key, value]) => <div key={key}><dt>{t(key === 'Present' ? 'glance.here' : key)}</dt><dd>{n(value)}</dd></div>)}<div><dt>{t('glance.late')}</dt><dd>{n(board.data.late)}</dd></div></dl>
        </Card>
      )}
      {own && (day.data || limited.length > 0) && (
        <Card title={t('glance.mine')} actions={<>{shows('/attendance') && <Link to="/attendance">{t('attendance')}</Link>}{shows('/leave') && <Link to="/leave">{t('leave')}</Link>}</>}>
          <dl className="figures">
            {day.data?.day && <div><dt>{t('glance.today')}</dt><dd className="words">{day.data.day.in ? `${clock(day.data.day.in)} – ${day.data.day.out ? clock(day.data.day.out) : ''}` : t(day.data.day.status)}</dd></div>}
            {limited.slice(0, 4).map((b) => <div key={b.leaveTypeId}><dt>{b.name}</dt><dd className="words">{days(b.balance)}</dd></div>)}
          </dl>
        </Card>
      )}
      {slip && (
        <Card title={t('glance.lastPay')} actions={<Link to={`/pay/${slip.id}`}>{t('glance.payslip')}</Link>}>
          <dl className="figures"><div><dt>{month(slip.month)} · {t('net')}</dt><dd>{money(slip.net)}</dd></div><div><dt>{t('gross')}</dt><dd className="words">{money(slip.gross)}</dd></div><div><dt>{t('deductions')}</dt><dd className="words">{money(slip.deductions)}</dd></div></dl>
          <p className="hint">{t('glance.paidOn', { date: date(slip.paidOn) })}</p>
        </Card>
      )}
      {learning.length > 0 && (
        <Card title={t('glance.learning')} actions={<Link to="/training">{t('seeAll')}</Link>}>
          <ul className="requests learning">{learning.slice(0, 4).map((x) => <li key={x.id}><Link to={`/training/learn/${x.id}`}>{x.title}</Link><Progress percent={x.percent} /><DueStatus due={x.due} isLate={x.isLate} /></li>)}</ul>
        </Card>
      )}
    </div>
  );
}

/** The last twelve months of the people that this person may see figures of. */
function Insights() {
  const { t, n } = useI18n();
  const now = today();
  const from = new Date(Date.UTC(Number(now.slice(0, 4)), Number(now.slice(5, 7)) - 12, 1)).toISOString().slice(0, 10);
  const view = useApi<AnalyticsView>(`/analytics?from=${from}&to=${now.slice(0, 7)}-01`, true, 3600);
  const v = view.data;
  if (!v) return null;
  const months = v.months.map((m) => m.month);
  return (
    <section className="tile-group">
      <h2>{t('glance.insights')} <Link to="/analytics">{t('seeAll')}</Link></h2>
      <div className="columns charts">
        <MonthChart title={t('ana.headcount')} kind="line" months={months} series={[{ name: t('ana.headcount'), values: v.months.map((m) => m.headcount) }]} format={(x) => n(x)} />
        <MonthChart title={t('ana.joinedAndLeft')} months={months} series={[{ name: t('ana.joined'), values: v.months.map((m) => m.joined) }, { name: t('ana.left'), values: v.months.map((m) => m.left) }]} format={(x) => n(x)} />
        {v.hasTime && v.months.some((m) => m.absentPercent !== null) && <MonthChart title={t('ana.absent')} kind="line" months={months} series={[{ name: t('ana.absent'), values: v.months.map((m) => m.absentPercent) }]} format={(x) => t('percent', { n: n(x) })} />}
      </div>
    </section>
  );
}

/** Approved seats that nobody holds now or has been promised. */
export function vacancies(positions: Position[], holders: Holders[]) {
  const taken = new Map(holders.map((h) => [h.positionId, h.taken]));
  return positions.filter((p) => p.isActive).reduce((sum, p) => sum + Math.max(0, p.approvedHeadcount - (taken.get(p.id) ?? 0)), 0);
}
