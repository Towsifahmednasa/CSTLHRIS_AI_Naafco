import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type AnalyticsChoices, type AnalyticsPart, type AnalyticsReading, type AnalyticsView, type Forecast, type MadeReport, type Me, type ReportColumn, type ReportData, type ReportPlanData, type ReportPlans, type ReportSection, type ReportSpec, type SurveyFigure, type SavedScenario, type ScenarioInput } from '../api';
import { Bars, MonthChart } from '../chart';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, Tabs, addDays, today, useMessage, useSave, useSend, type Choice } from '../ui';
import { behind, Builder, reportLink } from './Builder';
import { PeopleList } from './Engagement';

type Tab = 'figures' | 'build' | 'forecast' | 'reports' | 'plans' | 'settings';
const sections: ReportSection[] = ['Workforce', 'Time', 'Cost', 'Hiring', 'Training', 'Diversity'];

export function Analytics({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  // Whoever only gets reports sees those, and is not asked for more.
  const allowed = me.isManager || me.roles.some((r) => ['HrAdmin', 'HrHead', 'Payroll', 'Management'].includes(r));
  const choices = useApi<AnalyticsChoices>('/analytics/choices', allowed);
  const mayBuild = me.roles.some((r) => ['HrAdmin', 'HrHead', 'Payroll'].includes(r));
  const sources = useApi<{ data: ReportData; columns: ReportColumn[] }[]>('/analytics/builder', mayBuild);
  const report = params.get('report');
  if (report) return <ReportPage id={report} onBack={() => setParams({ tab: 'reports' })} />;
  if (!allowed) return <Page title={t('ana.title')} note={t('ana.note')}><Reports /></Page>;
  return (
    <Page title={t('ana.title')} note={t('ana.note')}>
      <Loaded query={choices}>{(c) => {
        const tabs: Tab[] = ['figures', ...(c.everybody ? ['forecast'] as Tab[] : []), ...(sources.data ? ['build'] as Tab[] : []), 'reports', ...(c.keepsReports ? ['plans'] as Tab[] : []), ...(c.keepsSettings ? ['settings'] as Tab[] : [])];
        const tab = tabs.find((x) => x === params.get('tab')) ?? tabs[0];
        return (
          <>
            <Tabs names={tabs.map((x) => [x, t(`ana.tab.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
            {tab === 'figures' && <Figures choices={c} mayBuild={mayBuild} />}
            {tab === 'forecast' && <ForecastTab choices={c} />}
            {tab === 'build' && sources.data && <Builder sources={sources.data} />}
            {tab === 'reports' && <Reports />}
            {tab === 'plans' && <Plans choices={c} />}
            {tab === 'settings' && <Settings />}
          </>
        );
      }}</Loaded>
    </Page>
  );
}

const monthsBack = (n: number) => { const d = new Date(`${today().slice(0, 7)}-01T00:00:00Z`); d.setUTCMonth(d.getUTCMonth() - n); return d.toISOString().slice(0, 7); };

function UnitChoice({ choices, value, onChange }: { choices: AnalyticsChoices; value: string; onChange: (id: string) => void }) {
  const { t } = useI18n();
  return <Field label={t('department')}><select value={value} onChange={(e) => onChange(e.target.value)}><option value="">{t('ana.wholeCompany')}</option>{choices.units.map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}</select></Field>;
}

function Figures({ choices, mayBuild }: { choices: AnalyticsChoices; mayBuild: boolean }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const presets: Record<string, [string, string]> = { last12: [monthsBack(11), monthsBack(0)], thisYear: [`${today().slice(0, 4)}-01`, monthsBack(0)], last3: [monthsBack(3), monthsBack(1)], lastMonth: [monthsBack(1), monthsBack(1)] };
  const [from, to, unit] = [params.get('from') ?? presets.last12[0], params.get('to') ?? presets.last12[1], params.get('unit') ?? ''];
  const [own, setOwn] = useState(false);
  const preset = own ? 'own' : Object.keys(presets).find((k) => presets[k][0] === from && presets[k][1] === to) ?? 'own';
  const set = (next: Record<string, string>) => setParams({ tab: 'figures', from, to, unit, ...next }, { replace: true });
  const query = `from=${from}-01&to=${to}-01${unit && `&unitId=${unit}`}`;
  const view = useApi<AnalyticsView>(`/analytics?${query}`, !!from && !!to);
  const [reading, setReading] = useState<{ query: string; text: AnalyticsReading }>();
  const explain = useSend(() => api.post<AnalyticsReading>(`/analytics/explain?${query}`, {}), (text) => setReading({ query, text }));
  const excel = useSend(() => download(`/analytics/export.xlsx?${query}`, 'analytics'));
  return (
    <>
      <div className="filters">
        <Field label={t('ana.period')}><select value={preset} onChange={(e) => { setOwn(e.target.value === 'own'); if (presets[e.target.value]) set({ from: presets[e.target.value][0], to: presets[e.target.value][1] }); }}>{[...Object.keys(presets), 'own'].map((k) => <option key={k} value={k}>{t(`ana.period.${k as 'last12' | 'thisYear' | 'last3' | 'lastMonth' | 'own'}`)}</option>)}</select></Field>
        {preset === 'own' && <><Field label={t('from')}><input type="month" value={from} max={monthsBack(0)} onChange={(e) => e.target.value && set({ from: e.target.value })} /></Field><Field label={t('to')}><input type="month" value={to} max={monthsBack(0)} onChange={(e) => e.target.value && set({ to: e.target.value })} /></Field></>}
        {choices.everybody && <UnitChoice choices={choices} value={unit} onChange={(id) => set({ unit: id })} />}
        <div className="actions">
          {choices.canExplain && <button disabled={explain.isPending || !view.data} onClick={() => explain.mutate(undefined)}>{t(explain.isPending ? 'thinking' : 'ana.explain')}</button>}
          <button disabled={excel.isPending || !view.data} onClick={() => excel.mutate(undefined)}>{t('excel')}</button>
        </div>
      </div>
      <ErrorNote error={explain.error ?? excel.error} />
      {reading?.query === query && (
        <Card title={t('ana.reading')}>
          <p className="notice">{t('draftText')}</p>
          <p>{reading.text.summary}</p>
          <ul className="points">{reading.text.points.map((p) => <li key={p}>{p}</li>)}</ul>
          {reading.text.questions.length > 0 && <><b>{t('ana.askNext')}</b><ul className="points">{reading.text.questions.map((p) => <li key={p}>{p}</li>)}</ul></>}
        </Card>
      )}
      <Loaded query={view}>{(v) => <Sheet view={v} canOpen={mayBuild} />}</Loaded>
      {choices.everybody && !unit && from && to && <SurveyScores from={from} to={to} />}
    </>
  );
}

/** What the surveys of the period said, one line for each. */
function SurveyScores({ from, to }: { from: string; to: string }) {
  const { t, n, date } = useI18n();
  const list = useApi<SurveyFigure[]>(`/analytics/surveys?from=${from}-01&to=${to}-01`);
  if (!list.data?.length) return null;
  return (
    <Card title={t('ana.surveys')}>
      <p className="hint">{t('ana.surveysNote')}</p>
      <div className="scroll"><table>
        <thead><tr><th>{t('ana.survey')}</th><th>{t('ana.closedOn')}</th><th className="num">{t('ana.answered')}</th><th className="num">{t('ana.agree')}</th></tr></thead>
        <tbody>{list.data.map((s) => <tr key={s.id}><td>{s.title}</td><td>{date(s.closedOn)}</td><td className="num">{t('ana.answeredOf', { n: n(s.answered), all: n(s.invited) })}</td><td className="num">{s.score === null ? t('ana.tooFew') : <span className="meter-line"><meter min={0} max={100} value={s.score} aria-hidden="true" />{t('percent', { n: s.score })}</span>}</td></tr>)}</tbody>
      </table></div>
    </Card>
  );
}

/** A number, and by how much it moved. Red and green only where more is plainly worse or better. */
function Tile({ name, value, now, before, unit = '', better, note }: { name: string; value: string; now?: number | null; before?: number | null; unit?: string; better?: 'more' | 'less'; note?: string }) {
  const { t, n } = useI18n();
  const change = now == null || before == null ? null : Math.round((now - before) * 10) / 10;
  const tone = !change || !better ? '' : (change > 0) === (better === 'more') ? 'up-good' : 'up-bad';
  return <Card><span>{name}</span><strong>{value}</strong>{change !== null && <small className={tone}>{change === 0 ? t('ana.same') : t(change > 0 ? 'ana.more' : 'ana.fewer', { n: n(Math.abs(change)) + unit })}</small>}{note && <small>{note}</small>}</Card>;
}

/** Large numbers in lakh and crore, for tiles and axes. */
export function useCompact() {
  const { t, n } = useI18n();
  const round = (value: number) => n(Math.round(value * 10) / 10);
  return (value: number) => (value >= 10_000_000 ? t('ana.crore', { n: round(value / 10_000_000) }) : value >= 100_000 ? t('ana.lakh', { n: round(value / 100_000) }) : round(value));
}

function Sheet({ view: v, canOpen = false }: { view: AnalyticsView; canOpen?: boolean }) {
  const { t, n, label, month, money } = useI18n();
  const percent = (value: number) => t('percent', { n: n(value) });
  const orDash = (value: number | null, say: (x: number) => string) => (value === null ? '–' : say(value));
  const cash = (value: number) => money(Math.round(value), v.currency);
  const [months, keys] = [v.months.map((m) => m.month), (parts: AnalyticsPart[], prefix: string) => parts.map((p) => ({ ...p, name: label(prefix + p.name, p.name === 'None' || p.name === 'NotGiven' ? t('ana.notGiven') : p.name) }))];
  const count = (value: number) => n(value);
  const hours = (value: number) => t('ana.hours', { n: n(value) });
  const compact = useCompact();
  const costMove = v.now.costPerHead !== null && v.before.costPerHead ? Math.round((1000 * (v.now.costPerHead - v.before.costPerHead)) / v.before.costPerHead) / 10 : null;
  return (
    <>
      <p className="hint">{t(v.isMyPeople ? 'ana.aboutMine' : v.unit ? 'ana.aboutUnit' : 'ana.aboutAll', { from: month(v.from), to: month(v.to), unit: v.unit ?? '' })} {t('ana.comparedTo', { n: v.monthsInPeriod })}</p>
      {v.hidesSmall && <p className="notice">{t('ana.hidesSmall', { n: v.smallestGroup })}</p>}
      <div className="kpis roomy">
        <Tile name={t('ana.headcount')} value={n(v.now.headcount)} now={v.now.headcount} before={v.before.headcount} note={v.isMyPeople || !v.now.seats ? undefined : t('ana.ofSeats', { n: v.now.seats })} />
        <Tile name={t('ana.turnover')} value={orDash(v.now.turnover, percent)} now={v.now.turnover} before={v.before.turnover} unit={t('ana.points')} better="less" note={t('ana.joinedLeft', { joined: n(v.now.joined), left: n(v.now.left) })} />
        {v.hasTime && <Tile name={t('ana.absent')} value={orDash(v.now.absentPercent, percent)} now={v.now.absentPercent} before={v.before.absentPercent} unit={t('ana.points')} better="less" note={v.attendanceMonths < v.monthsInPeriod ? t('ana.closedMonths', { n: n(v.attendanceMonths), of: n(v.monthsInPeriod) }) : undefined} />}
        {v.hasCost && <Tile name={t('ana.cost')} value={orDash(v.now.cost, (x) => `${v.currency} ${compact(x)}`)} note={v.now.costPerHead === null ? v.costMonths === 0 ? t('ana.noCost') : undefined : `${t('ana.perHead', { money: cash(v.now.costPerHead) })}${costMove === null ? '' : ` (${costMove > 0 ? '+' : costMove < 0 ? '−' : ''}${percent(Math.abs(costMove))})`}`} />}
        {v.training && <Tile name={t('ana.trained')} value={orDash(v.training.percent, percent)} note={v.training.given === 0 ? t('ana.noTraining') : t('ana.trainingLate', { n: v.training.late })} />}
        {v.hiring && <Tile name={t('ana.openSeats')} value={n(v.hiring.openSeats)} note={v.hiring.lateJobs > 0 ? t('ana.lateJobs', { n: v.hiring.lateJobs }) : v.hiring.daysToFill !== null ? t('ana.daysToFill', { n: v.hiring.daysToFill }) : undefined} />}
      </div>
      <div className="columns charts">
        <MonthChart title={t('ana.headcount')} note={t('ana.atMonthEnd')} kind="line" months={months} series={[{ name: t('ana.headcount'), values: v.months.map((m) => m.headcount) }]} format={count} short={compact} />
        <MonthChart title={t('ana.joinedAndLeft')} months={months} series={[{ name: t('ana.joined'), values: v.months.map((m) => m.joined) }, { name: t('ana.left'), values: v.months.map((m) => m.left) }]} format={count} />
        {v.hasCost && <MonthChart title={t('ana.cost')} note={t('ana.costNote')} months={months} series={[{ name: t('ana.cost'), values: v.months.map((m) => m.cost) }]} format={cash} short={compact} />}
        {v.hasTime && <>
          <MonthChart title={t('ana.absent')} note={t('ana.absentNote')} kind="line" months={months} series={[{ name: t('ana.absent'), values: v.months.map((m) => m.absentPercent) }]} format={percent} />
          <MonthChart title={t('ana.overtime')} months={months} series={[{ name: t('ana.overtime'), values: v.months.map((m) => m.overtimeHours) }]} format={hours} short={compact} />
        </>}
      </div>
      {canOpen && <p className="actions">{([['people', behind.byDepartment], ['joined', behind.joined], ['left', behind.left], ...(v.hasTime ? [['absent', behind.mostAbsent]] : [])] as [string, ReportSpec][]).map(([key, spec]) => (
        <Link key={key} className="button" to={reportLink({ ...spec, months: v.monthsInPeriod, filters: [...spec.filters, ...(v.unit && v.units.length === 1 ? [{ column: 'department', op: 'Is' as const, value: v.unit }] : [])] })}>{label(`ana.open.${key}`, key)}</Link>
      ))}</p>}
      <Card title={t('ana.byUnit')}>
        {v.units.length === 0 ? <p className="empty">{t('chart.nothing')}</p> : (
          <div className="scroll"><table>
            <thead><tr><th>{t('department')}</th><th className="num">{t('ana.headcount')}</th>{!v.isMyPeople && <th className="num">{t('seats')}</th>}<th className="num">{t('ana.joined')}</th><th className="num">{t('ana.left')}</th><th className="num">{t('ana.turnover')}</th>{v.hasTime && <><th className="num">{t('ana.absent')}</th><th className="num">{t('ana.overtime')}</th></>}{v.hasCost && <th className="num">{t('ana.cost')}</th>}{v.training && <th className="num">{t('ana.trained')}</th>}</tr></thead>
            <tbody>{v.units.map((u) => <tr key={u.id}><td>{canOpen ? <Link to={reportLink({ ...behind.peopleList, filters: [{ column: 'department', op: 'Is', value: u.name }] })}>{u.name}</Link> : u.name}</td><td className="num">{n(u.headcount)}</td>{!v.isMyPeople && <td className="num">{n(u.seats)}</td>}<td className="num">{n(u.joined)}</td><td className="num">{n(u.left)}</td><td className="num">{orDash(u.turnover, percent)}</td>{v.hasTime && <><td className="num">{orDash(u.absentPercent, percent)}</td><td className="num">{orDash(u.overtimeHours, hours)}</td></>}{v.hasCost && <td className="num">{orDash(u.cost, cash)}</td>}{v.training && <td className="num">{orDash(u.trainedPercent, percent)}</td>}</tr>)}</tbody>
          </table></div>
        )}
      </Card>
      <div className="columns">
        <Bars title={t('ana.byGrade')} parts={v.grades} format={count} />
        <Bars title={t('ana.byService')} parts={keys(v.service, 'ana.service.')} format={count} />
        <Bars title={t('ana.byContract')} parts={keys(v.contracts, '')} format={count} />
        <Bars title={t('ana.whyLeft')} parts={v.reasons} format={count} note={v.now.leftEarly > 0 ? t('ana.leftEarly', { n: v.now.leftEarly }) : undefined} />
        {v.leaveTypes && <Bars title={t('ana.leaveDays')} parts={v.leaveTypes} format={count} />}
        {v.genders && <Bars title={t('ana.byGender')} parts={keys(v.genders, '')} format={count} />}
        {v.ages && <Bars title={t('ana.byAge')} parts={keys(v.ages, 'ana.age.')} format={count} />}
        {v.hiring && <>
          <Bars title={t('ana.funnel')} parts={keys(v.hiring.funnel, '')} format={count} note={v.hiring.daysToHire === null ? undefined : t('ana.daysToHire', { n: v.hiring.daysToHire })} />
          <Bars title={t('ana.channels')} parts={keys(v.hiring.channels, 'channel.')} format={count} note={v.hiring.hiredBy.length ? t('ana.hiredBy', { list: keys(v.hiring.hiredBy, 'channel.').map((p) => `${p.name} ${n(p.value ?? 0)}`).join(', ') }) : undefined} />
        </>}
      </div>
    </>
  );
}

function ForecastTab({ choices }: { choices: AnalyticsChoices }) {
  const [unit, setUnit] = useState('');
  const [kept, setKept] = useState<ScenarioInput>();
  const start = useApi<Forecast>(`/analytics/forecast${unit && `?unitId=${unit}`}`);
  return (
    <>
      <div className="filters"><UnitChoice choices={choices} value={unit} onChange={(id) => { setKept(undefined); setUnit(id); }} /></div>
      <Loaded query={start}>{(f) => <Scenarios key={unit} start={f} unit={unit} kept={kept} onOther={(input) => { setKept(input); setUnit(input.unitId ?? ''); }} />}</Loaded>
    </>
  );
}

function Scenarios({ start, unit, kept, onOther }: { start: Forecast; unit: string; kept?: ScenarioInput; onOther: (input: ScenarioInput) => void }) {
  const { t, n, month, money, date } = useI18n();
  const message = useMessage();
  const [input, setInput] = useState<ScenarioInput>(kept ?? { ...start.suggested, unitId: unit || null });
  const [naming, setNaming] = useState(false);
  const saved = useApi<SavedScenario[]>('/analytics/scenarios');
  const [shown, setShown] = useState(start);
  const work = useSend((next: ScenarioInput) => api.post<Forecast>('/analytics/forecast', next), setShown);
  // Kept assumptions for another department were opened: work them out at once.
  useEffect(() => { if (kept) work.mutate(kept); }, []);
  const compact = useCompact();
  const save = useSave((form) => api.post('/analytics/scenarios', { name: form.get('name'), input }), () => { message(t('saved')); setNaming(false); });
  const remove = useSend((id: string) => api.remove(`/analytics/scenarios/${id}`));
  const set = (key: keyof ScenarioInput) => (e: { target: { value: string } }) => setInput({ ...input, [key]: Number(e.target.value) });
  const cash = (value: number) => money(Math.round(value), start.currency);
  const last = shown.months[shown.months.length - 1];
  const open = (s: SavedScenario) => {
    if ((s.input.unitId ?? '') !== unit) { onOther(s.input); return; }
    setInput(s.input);
    work.mutate(s.input);
  };
  return (
    <>
      <Card title={t('ana.assumptions')}>
        <p className="hint">{t('ana.assumptionsNote')}</p>
        <form className="form" onSubmit={(e) => { e.preventDefault(); work.mutate(input); }}>
          <Field label={t('ana.monthsAhead')}><input type="number" required min={3} max={36} value={input.months} onChange={set('months')} /></Field>
          <Field label={t('ana.joinersPerMonth')}><input type="number" required min={0} max={10000} step="0.1" value={input.joinersPerMonth} onChange={set('joinersPerMonth')} /></Field>
          <Field label={t('ana.leaversPercent')}><input type="number" required min={0} max={95} step="0.1" value={input.leaversPercent} onChange={set('leaversPercent')} /></Field>
          {start.costPerHead !== null && <><Field label={t('ana.raisePercent')}><input type="number" required min={-50} max={100} step="0.1" value={input.raisePercent} onChange={set('raisePercent')} /></Field>
            <Field label={t('ana.raiseInMonth')}><select value={input.raiseInMonth} onChange={set('raiseInMonth')}>{start.months.length > 0 && Array.from({ length: input.months || 1 }, (_, i) => { const d = new Date(`${start.months[0].month}T00:00:00Z`); d.setUTCMonth(d.getUTCMonth() + i); return <option key={i} value={i + 1}>{month(d.toISOString().slice(0, 10))}</option>; })}</select></Field></>}
          <div className="wide actions"><button className="primary" disabled={work.isPending}>{t('ana.calculate')}</button><button type="button" onClick={() => setNaming(true)}>{t('ana.keep')}</button></div>
        </form>
        <ErrorNote error={work.error} />
      </Card>
      <div className="kpis roomy">
        <Tile name={t('ana.today')} value={n(shown.headcount)} />
        <Tile name={t('ana.peopleIn', { month: month(last.month) })} value={n(Math.round(last.headcount))} now={Math.round(last.headcount)} before={shown.headcount} />
        {shown.cost !== null && shown.costUnchanged !== null && <><Tile name={t('ana.costOf', { n: shown.months.length })} value={`${start.currency} ${compact(shown.cost)}`} /><Tile name={t('ana.costDifference')} value={`${shown.cost < shown.costUnchanged ? '−' : '+'}${start.currency} ${compact(Math.abs(shown.cost - shown.costUnchanged))}`} note={t('ana.costUnchanged', { money: cash(shown.costUnchanged) })} /></>}
      </div>
      {start.costPerHead === null && <p className="hint">{t('ana.noCostForecast')}</p>}
      {shown.known.length > 0 && <p className="hint">{t('ana.known', { list: shown.known.map((k) => `${month(k.month)}: +${n(k.joined)} −${n(k.left)}`).join('; ') })}</p>}
      <div className="columns charts">
        <MonthChart title={t('ana.headcountAhead')} kind="line" months={shown.months.map((m) => m.month)} series={[{ name: t('ana.headcount'), values: shown.months.map((m) => m.headcount) }]} format={(v) => n(v)} />
        {shown.cost !== null && <MonthChart title={t('ana.costAhead')} months={shown.months.map((m) => m.month)} series={[{ name: t('ana.cost'), values: shown.months.map((m) => m.cost) }]} format={cash} short={compact} />}
      </div>
      <Card title={t('ana.kept')}>
        <Loaded query={saved}>{(list) => list.length === 0 ? <p className="empty">{t('ana.noneKept')}</p> : (
          <ul className="requests">{list.map((s) => <li key={s.id}><button className="link" onClick={() => open(s)}>{s.name}</button><span>{t('ana.scenarioLine', { months: n(s.input.months), joiners: n(s.input.joinersPerMonth), leavers: n(s.input.leaversPercent), raise: n(s.input.raisePercent) })}</span><small>{s.byName}, {date(s.at.slice(0, 10))}</small>{s.canDelete && <button className="link" disabled={remove.isPending} onClick={() => remove.mutate(s.id)}>{t('remove')}</button>}</li>)}</ul>
        )}</Loaded>
        <ErrorNote error={remove.error} />
      </Card>
      {naming && <FormDialog title={t('ana.keep')} submit={t('save')} onClose={() => setNaming(false)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}><div className="wide"><Field label={t('name')}><input name="name" required maxLength={100} /></Field></div></FormDialog>}
    </>
  );
}

function Reports() {
  const { t, time } = useI18n();
  const [, setParams] = useSearchParams();
  const list = useApi<MadeReport[]>('/analytics/reports');
  return (
    <Card title={t('ana.tab.reports')}>
      <p className="hint">{t('ana.reportsNote')}</p>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('ana.noReports')}</p> : <ul className="requests">{all.map((r) => <li key={r.id}><button className="link" onClick={() => setParams({ report: r.id })}>{r.name}</button><span>{time(r.at)}</span></li>)}</ul>}</Loaded>
    </Card>
  );
}

function ReportPage({ id, onBack }: { id: string; onBack: () => void }) {
  const { t, time } = useI18n();
  const report = useApi<MadeReport & { view: AnalyticsView }>(`/analytics/reports/${id}`);
  const excel = useSend(() => download(`/analytics/reports/${id}/export.xlsx`, 'analytics'));
  return (
    <Page title={report.data?.name ?? t('ana.title')} note={report.data && t('ana.madeAt', { time: time(report.data.at) })} actions={<><button className="link" onClick={onBack}>{t('ana.backToReports')}</button><button disabled={excel.isPending || !report.data} onClick={() => excel.mutate(undefined)}>{t('excel')}</button></>}>
      <ErrorNote error={excel.error} />
      <Loaded query={report}>{(r) => <Sheet view={r.view} />}</Loaded>
    </Page>
  );
}

function Plans({ choices }: { choices: AnalyticsChoices }) {
  const { t, date, n } = useI18n();
  const message = useMessage();
  const plans = useApi<ReportPlans>('/analytics/plans');
  const [open, setOpen] = useState<{ id?: string; data?: ReportPlanData; nextOn?: string }>();
  const make = useSend((id: string) => api.post(`/analytics/plans/${id}/make`, {}), () => message(t('ana.made')));
  return (
    <Card title={t('ana.tab.plans')} actions={<button className="primary" onClick={() => setOpen({})}>{t('ana.newPlan')}</button>}>
      <p className="hint">{t('ana.plansNote')}</p>
      <ErrorNote error={make.error} />
      <Loaded query={plans}>{(p) => (
        <>
          {p.items.length === 0 ? <p className="empty">{t('ana.noPlans')}</p> : (
            <div className="scroll"><table>
              <thead><tr><th>{t('name')}</th><th>{t('ana.every')}</th><th>{t('ana.shows')}</th><th>{t('ana.nextOn')}</th><th className="num">{t('ana.readers')}</th><th /></tr></thead>
              <tbody>{p.items.map((x) => <tr key={x.id}><td><button className="link" onClick={() => setOpen(x)}>{x.data.name}</button><br /><small>{choices.units.find((u) => u.id === x.data.unitId)?.name ?? t('ana.wholeCompany')}</small></td><td>{t(`ana.every.${x.data.every}`)}</td><td>{x.data.sections.map((s) => t(`ana.section.${s}`)).join(', ')}</td><td>{x.data.isActive ? date(x.nextOn) : <span className="status">{t('ana.paused')}</span>}</td><td className="num">{n(x.data.userIds.length + x.data.employmentIds.length)}</td><td className="num"><button disabled={make.isPending} onClick={() => make.mutate(x.id)}>{t('ana.makeNow')}</button></td></tr>)}</tbody>
            </table></div>
          )}
          {open && <PlanDialog plan={open} plans={p} choices={choices} onClose={() => setOpen(undefined)} />}
        </>
      )}</Loaded>
    </Card>
  );
}

function PlanDialog({ plan, plans, choices, onClose }: { plan: { id?: string; data?: ReportPlanData; nextOn?: string }; plans: ReportPlans; choices: AnalyticsChoices; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const d = plan.data;
  const [people, setPeople] = useState<Choice[]>(() => (d?.employmentIds ?? []).map((id) => ({ id, name: plans.people.find((p) => p.id === id)?.name ?? '–' })));
  const save = useSave((form) => {
    const data = { name: form.get('name'), unitId: form.get('unitId') || null, sections: form.getAll('sections'), every: form.get('every'), span: Number(form.get('span')), userIds: form.getAll('userIds'), employmentIds: people.map((p) => p.id), isActive: form.has('isActive') };
    return plan.id ? api.put(`/analytics/plans/${plan.id}`, { data, nextOn: form.get('nextOn') }) : api.post('/analytics/plans', { data, nextOn: form.get('nextOn') });
  }, () => { message(t('saved')); onClose(); });
  const next = plan.nextOn && plan.nextOn >= today() ? plan.nextOn : undefined;
  // The 5th of the next month: by then attendance and payroll of the last one are often closed.
  const suggested = `${addDays(`${today().slice(0, 7)}-28`, 5).slice(0, 7)}-05`;
  return (
    <FormDialog title={d?.name ?? t('ana.newPlan')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('name')}><input name="name" required maxLength={100} defaultValue={d?.name} /></Field>
      <Field label={t('department')}><select name="unitId" defaultValue={d?.unitId ?? ''}><option value="">{t('ana.wholeCompany')}</option>{choices.units.map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}</select></Field>
      <Field label={t('ana.every')}><select name="every" defaultValue={d?.every ?? 'Month'}>{(['Month', 'Quarter', 'Year'] as const).map((e) => <option key={e} value={e}>{t(`ana.every.${e}`)}</option>)}</select></Field>
      <Field label={t('ana.span')}><select name="span" defaultValue={d?.span ?? 12}>{[1, 3, 6, 12].map((s) => <option key={s} value={s}>{t('ana.lastMonths', { n: s })}</option>)}</select></Field>
      <Field label={t(plan.id ? 'ana.nextOn' : 'ana.firstOn')}><input name="nextOn" type="date" required min={today()} defaultValue={next ?? suggested} /></Field>
      <fieldset className="wide"><legend>{t('ana.shows')}</legend>{sections.map((s) => <Check key={s} name="sections" value={s} on={d ? d.sections.includes(s) : s !== 'Diversity' && s !== 'Cost'}>{t(`ana.section.${s}`)}</Check>)}</fieldset>
      <fieldset className="wide"><legend>{t('ana.readers')}</legend>{plans.accounts.map((a) => <Check key={a.userId} name="userIds" value={a.userId} on={d?.userIds.includes(a.userId)}>{a.name}</Check>)}</fieldset>
      <div className="wide"><PeopleList label={t('ana.otherReaders')} value={people} onChange={setPeople} /><p className="hint">{t('ana.readersNote')}</p></div>
      <div className="wide"><Check name="isActive" on={d?.isActive ?? true}>{t('ana.isActive')}</Check></div>
    </FormDialog>
  );
}

function Settings() {
  const { t } = useI18n();
  const message = useMessage();
  const settings = useApi<{ smallestGroup: number; showsDiversity: boolean }>('/analytics/settings');
  const save = useSave((form) => api.put('/analytics/settings', { smallestGroup: Number(form.get('smallestGroup')), showsDiversity: form.has('showsDiversity') }), () => message(t('saved')));
  return (
    <Card title={t('ana.tab.settings')}>
      <Loaded query={settings}>{(s) => (
        <form className="form" onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
          <div><Field label={t('ana.smallestGroup')}><input name="smallestGroup" type="number" required min={3} max={50} defaultValue={s.smallestGroup} /></Field><p className="hint">{t('ana.smallestGroupNote')}</p></div>
          <div className="wide"><Check name="showsDiversity" on={s.showsDiversity}>{t('ana.showsDiversity')}</Check><p className="hint">{t('ana.showsDiversityNote')}</p></div>
          <div className="wide"><button className="primary" disabled={save.isPending}>{t('save')}</button><ErrorNote error={save.error} /></div>
        </form>
      )}</Loaded>
    </Card>
  );
}
