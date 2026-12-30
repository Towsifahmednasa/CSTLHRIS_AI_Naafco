import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, download, useApi, type BuiltReport, type Department, type FilterOp, type MeasureHow, type ReportColumn, type ReportData, type ReportSpec, type SavedReport } from '../api';
import { Bars, MonthChart } from '../chart';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, useMessage, useSave, useSend } from '../ui';

const count = { how: 'Count' as MeasureHow, column: null };
const sum = (column: string) => ({ how: 'Sum' as MeasureHow, column });
const average = (column: string) => ({ how: 'Average' as MeasureHow, column });
const spec = (data: ReportData, more: Partial<ReportSpec>): ReportSpec => ({ data, months: 12, columns: [], filters: [], groupBy: [], measures: [], sortBy: null, isDescending: false, ...more });

/** Reports that every company asks for. Each is only a beginning, to be changed and kept. */
const library = {
  peopleList: spec('People', { columns: ['employeeNo', 'name', 'department', 'position', 'grade', 'manager', 'hireDate'] }),
  byDepartment: spec('People', { groupBy: ['department'], measures: [count, average('serviceYears')], sortBy: 'Count', isDescending: true }),
  gradeInDepartment: spec('People', { groupBy: ['department', 'grade'], measures: [count] }),
  byManager: spec('People', { groupBy: ['manager'], measures: [count], sortBy: 'Count', isDescending: true }),
  joined: spec('Movements', { columns: ['date', 'employeeNo', 'name', 'department', 'position', 'manager'], filters: [{ column: 'movement', op: 'Is', value: 'Joined' }], sortBy: 'date', isDescending: true }),
  left: spec('Movements', { columns: ['date', 'name', 'department', 'position', 'reason', 'serviceYears'], filters: [{ column: 'movement', op: 'Is', value: 'Left' }], sortBy: 'date', isDescending: true }),
  whyLeft: spec('Movements', { groupBy: ['reason'], measures: [count, average('serviceYears')], filters: [{ column: 'movement', op: 'Is', value: 'Left' }], sortBy: 'Count', isDescending: true }),
  leaveByType: spec('Leave', { groupBy: ['leaveType'], measures: [sum('days'), count], sortBy: 'Sum:days', isDescending: true }),
  leaveByMonth: spec('Leave', { groupBy: ['month'], measures: [sum('days')] }),
  mostAbsent: spec('Attendance', { groupBy: ['name', 'department'], measures: [sum('absentDays'), sum('lateDays')], sortBy: 'Sum:absentDays', isDescending: true, months: 3 }),
  overtime: spec('Attendance', { groupBy: ['department'], measures: [sum('overtimeHours')], sortBy: 'Sum:overtimeHours', isDescending: true }),
  costByMonth: spec('Cost', { groupBy: ['month'], measures: [sum('cost'), count] }),
  costByDepartment: spec('Cost', { groupBy: ['department'], measures: [sum('cost'), average('gross')], sortBy: 'Sum:cost', isDescending: true }),
  trainingLate: spec('Training', { columns: ['name', 'department', 'manager', 'isMandatory'], filters: [{ column: 'isLate', op: 'Is', value: 'true' }] }),
  channels: spec('Hiring', { groupBy: ['channel'], measures: [count, average('daysToHire')], sortBy: 'Count', isDescending: true }),
  hiringSteps: spec('Hiring', { groupBy: ['department', 'step'], measures: [count] }),
} as const;
type LibraryName = keyof typeof library;

/** The address of a report that is put together already, for links from a figure to the people behind it. */
export const reportLink = (of: Partial<ReportSpec> & { data: ReportData }) => `/analytics?tab=build&spec=${encodeURIComponent(JSON.stringify(spec(of.data, of)))}`;
export const behind = library;

type Source = { data: ReportData; columns: ReportColumn[] };

export function Builder({ sources }: { sources: Source[] }) {
  const { t, label } = useI18n();
  const [params, setParams] = useSearchParams();
  const saved = useApi<SavedReport[]>('/analytics/saved');
  const message = useMessage();
  const asked = params.get('spec');
  const open = (next: ReportSpec, id = '') => setParams({ tab: 'build', spec: JSON.stringify(next), ...(id && { id }) });
  const remove = useSend((id: string) => api.remove(`/analytics/saved/${id}`), () => message(t('saved')));
  const given = read(asked);
  if (given && sources.some((s) => s.data === given.data)) {
    const kept = saved.data?.find((s) => s.id === params.get('id'));
    return <Editor key={`${asked} ${kept?.id ?? ''}`} start={given} kept={kept} sources={sources} onOpen={open} onBack={() => setParams({ tab: 'build' })} />;
  }
  const may = (s: ReportSpec) => sources.some((x) => x.data === s.data && [...s.columns, ...s.groupBy].every((c) => x.columns.some((y) => y.key === c)));
  return (
    <>
      <Card title={t('build.kept')} actions={<button className="primary" onClick={() => open(spec(sources[0].data, { columns: sources[0].columns.slice(0, 5).map((c) => c.key) }))}>{t('build.new')}</button>}>
        <ErrorNote error={saved.error ?? remove.error} />
        {saved.data?.length === 0 && <p className="empty">{t('build.noneKept')}</p>}
        <ul className="requests">{saved.data?.map((s) => (
          <li key={s.id}><button className="link" onClick={() => open(s.spec, s.id)}>{s.name}</button><span>{t(`build.data.${s.spec.data}`)}{s.isShared && ` · ${t('build.sharedBy', { name: s.byName })}`}</span>
            {s.isMine && <button className="link" disabled={remove.isPending} onClick={() => remove.mutate(s.id)}>{t('remove')}</button>}</li>
        ))}</ul>
      </Card>
      <Card title={t('build.library')}>
        <p className="hint">{t('build.libraryNote')}</p>
        <div className="report-cards">{(Object.keys(library) as LibraryName[]).filter((k) => may(library[k])).map((k) => (
          <button key={k} onClick={() => open(library[k])}><small>{t(`build.data.${library[k].data}`)}</small><b>{label(`build.ready.${k}`, k)}</b></button>
        ))}</div>
      </Card>
    </>
  );
}

function read(text: string | null): ReportSpec | undefined {
  try { return text ? { ...spec('People', {}), ...(JSON.parse(text) as ReportSpec) } : undefined; } catch { return undefined; }
}

const opsOf = (type: ReportColumn['type']): FilterOp[] => (type === 'Text' ? ['Is', 'IsNot', 'Contains'] : type === 'YesNo' ? ['Is'] : ['Is', 'AtLeast', 'AtMost']);

function Editor({ start, kept, sources, onOpen, onBack }: { start: ReportSpec; kept?: SavedReport; sources: Source[]; onOpen: (s: ReportSpec, id?: string) => void; onBack: () => void }) {
  const { t, n, label } = useI18n();
  const message = useMessage();
  const [now, setNow] = useState(start);
  const [naming, setNaming] = useState(false);
  const [shown, setShown] = useState<{ spec: ReportSpec; report: BuiltReport }>();
  const run = useSend((of: ReportSpec) => api.post<BuiltReport>('/analytics/builder/run', of), (report, of) => setShown({ spec: of, report }));
  useEffect(() => run.mutate(start), []);
  const excel = useSend(() => download('/analytics/builder/export.xlsx', 'report.xlsx', now));
  const save = useSave((form) => {
    const body = { name: form.get('name'), spec: now, isShared: form.get('isShared') === 'on' };
    return kept?.isMine && form.get('asNew') !== 'on' ? api.put<{ id: string }>(`/analytics/saved/${kept.id}`, body) : api.post<{ id: string }>('/analytics/saved', body);
  }, ({ id }) => { message(t('saved')); setNaming(false); onOpen(now, id); });
  const columns = sources.find((s) => s.data === now.data)!.columns;
  const numbers = columns.filter((c) => c.type === 'Number' || c.type === 'Money');
  const change = (next: Partial<ReportSpec>) => { const all = { ...now, ...next }; setNow(all); if (isWhole(all)) run.mutate(all); };
  const name = (key: string) => label(`build.column.${key}`, key);
  const isGrouped = now.groupBy.length > 0;
  const filter = (i: number, next: Partial<ReportSpec['filters'][number]>) => change({ filters: now.filters.map((f, k) => (k === i ? { ...f, ...next } : f)) });
  const typeOf = (key: string) => columns.find((c) => c.key === key)?.type ?? 'Text';
  return (
    <>
      <div className="card-head"><div><button className="link" onClick={onBack}>{t('build.back')}</button><h2>{kept?.name ?? t('build.new')}</h2></div>
        <div className="actions"><button disabled={excel.isPending || !shown} onClick={() => excel.mutate(undefined)}>{t('excel')}</button><button className="primary" disabled={!shown} onClick={() => setNaming(true)}>{t('build.keep')}</button></div></div>
      <Card>
        <div className="filters">
          <Field label={t('build.about')}><select value={now.data} onChange={(e) => {
            const next = sources.find((s) => s.data === e.target.value)!;
            change(spec(next.data, { columns: next.columns.slice(0, 6).map((c) => c.key), months: now.months }));
          }}>{sources.map((s) => <option key={s.data} value={s.data}>{t(`build.data.${s.data}`)}</option>)}</select></Field>
          {now.data !== 'People' && now.data !== 'Training' && <Field label={t('ana.period')}><select value={now.months} onChange={(e) => change({ months: Number(e.target.value) })}>{[...new Set([1, 3, 6, 12, 24, 36, now.months])].sort((a, b) => a - b).map((m) => <option key={m} value={m}>{t('build.lastMonths', { n: m })}</option>)}</select></Field>}
          {[0, 1].map((i) => (i === 0 || isGrouped) && (
            <Field key={i} label={t(i === 0 ? 'build.groupBy' : 'build.thenBy')}><select value={now.groupBy[i] ?? ''} onChange={(e) => {
              const groupBy = [...now.groupBy.slice(0, i), ...(e.target.value ? [e.target.value] : []), ...(i === 0 && e.target.value ? now.groupBy.slice(1).filter((g) => g !== e.target.value) : [])];
              change(groupBy.length > 0 ? { groupBy, measures: now.measures.length > 0 ? now.measures : [count], sortBy: null } : { groupBy, sortBy: null, columns: now.columns.length > 0 ? now.columns : columns.slice(0, 6).map((c) => c.key) });
            }}><option value="">{t(i === 0 ? 'build.noGroup' : 'build.nothing')}</option>{columns.filter((c) => c.type !== 'Money' && (i === 0 || c.key !== now.groupBy[0])).map((c) => <option key={c.key} value={c.key}>{name(c.key)}</option>)}</select></Field>
          ))}
        </div>
        <fieldset className="chips"><legend>{t(isGrouped ? 'build.measures' : 'build.columns')}</legend>
          {isGrouped ? [count, ...numbers.flatMap((c) => [sum(c.key), average(c.key)])].map((m) => {
            const on = now.measures.some((x) => x.how === m.how && x.column === m.column);
            return <button key={`${m.how}${m.column}`} aria-pressed={on} onClick={() => change({ measures: on ? now.measures.filter((x) => x.how !== m.how || x.column !== m.column) : [...now.measures, m] })}>{m.column ? t(`build.how.${m.how as 'Sum'}`, { name: name(m.column) }) : t('build.count')}</button>;
          }) : columns.map((c) => {
            const on = now.columns.includes(c.key);
            return <button key={c.key} aria-pressed={on} onClick={() => change({ columns: on ? now.columns.filter((x) => x !== c.key) : [...now.columns, c.key] })}>{name(c.key)}</button>;
          })}
        </fieldset>
        {now.filters.map((f, i) => (
          <div key={i} className="filters">
            <Field label={t('build.where')}><select value={f.column} onChange={(e) => filter(i, { column: e.target.value, op: 'Is', value: typeOf(e.target.value) === 'YesNo' ? 'true' : '' })}>{columns.map((c) => <option key={c.key} value={c.key}>{name(c.key)}</option>)}</select></Field>
            <Field label={t('build.condition')}><select value={f.op} onChange={(e) => filter(i, { op: e.target.value as FilterOp })}>{opsOf(typeOf(f.column)).map((o) => <option key={o} value={o}>{t(`build.op.${o}`)}</option>)}</select></Field>
            <Field label={t('build.value')}><FilterValue column={f.column} type={typeOf(f.column)} value={f.value} onChange={(value) => filter(i, { value })} /></Field>
            <button className="link" onClick={() => change({ filters: now.filters.filter((_, k) => k !== i) })}>{t('remove')}</button>
          </div>
        ))}
        {now.filters.length < 10 && <button className="link" onClick={() => setNow({ ...now, filters: [...now.filters, { column: 'department', op: 'Is', value: '' }] })}>{t('build.addFilter')}</button>}
      </Card>
      {!isWhole(now) && <p className="notice">{t('build.notWhole')}</p>}
      <ErrorNote error={run.error ?? excel.error} />
      {shown && <Outcome {...shown} onSort={(sortBy) => change({ sortBy, isDescending: now.sortBy === sortBy && !now.isDescending })} />}
      {naming && (
        <FormDialog title={t('build.keep')} submit={t('save')} onClose={() => setNaming(false)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <div className="wide"><Field label={t('name')}><input name="name" required maxLength={100} defaultValue={kept?.name} /></Field></div>
          <div className="wide"><Check name="isShared" on={kept?.isShared}>{t('build.share')}</Check>{kept?.isMine && <Check name="asNew">{t('build.asNew')}</Check>}</div>
          <p className="wide hint">{t('build.keepNote', { n: n(now.months) })}</p>
        </FormDialog>
      )}
    </>
  );
}

const isWhole = (s: ReportSpec) => (s.groupBy.length > 0 ? s.measures.length > 0 : s.columns.length > 0) && s.filters.every((f) => f.value.trim() !== '');

/** Words that the program itself uses for a value, by column. */
const coded: Record<string, string[]> = {
  movement: ['Joined', 'Left'], contract: ['Permanent', 'FixedTerm', 'Temporary', 'Intern'], step: ['Applied', 'Screening', 'Interview', 'Offer', 'Hired'], gender: ['Female', 'Male', 'Other'],
};

function FilterValue({ column, type, value, onChange }: { column: string; type: ReportColumn['type']; value: string; onChange: (value: string) => void }) {
  const { t, label } = useI18n();
  const units = useApi<Department[]>('/organization/departments', column === 'department');
  const [text, setText] = useState(value);
  useEffect(() => setText(value), [value, column]);
  if (type === 'YesNo') return <select value={value} onChange={(e) => onChange(e.target.value)}><option value="true">{t('yes')}</option><option value="false">{t('no')}</option></select>;
  const list = coded[column] ?? (column === 'department' ? units.data?.map((c) => c.name) : undefined);
  if (list) return <select value={value} onChange={(e) => onChange(e.target.value)}><option value="">{t('choose')}</option>{list.map((v) => <option key={v} value={v}>{coded[column] ? label(`build.value.${v}`, v) : v}</option>)}</select>;
  return <input type={type === 'Date' ? 'date' : type === 'Text' ? (column === 'month' ? 'month' : 'text') : 'number'} step="any" value={text} onChange={(e) => { setText(e.target.value); if (type === 'Date' || column === 'month') onChange(e.target.value); }}
    onBlur={() => text !== value && onChange(text)} onKeyDown={(e) => e.key === 'Enter' && onChange(text)} />;
}

function Outcome({ spec: s, report: r, onSort }: { spec: ReportSpec; report: BuiltReport; onSort: (key: string) => void }) {
  const { t, n, date, month, money, label } = useI18n();
  const title = (key: string) => {
    const [how, column] = key.split(':');
    return key === 'Count' ? t('build.count') : column ? t(`build.how.${how as 'Sum'}`, { name: label(`build.column.${column}`, column) }) : label(`build.column.${key}`, key);
  };
  const say = (value: BuiltReport['rows'][number][number], c: ReportColumn) => {
    if (value === null) return '–';
    if (c.type === 'YesNo') return t(value ? 'yes' : 'no');
    if (c.type === 'Date') return date(String(value));
    if (c.type === 'Money') return money(Number(value), r.currency);
    if (c.type === 'Number') return n(Number(value));
    return c.key === 'month' ? month(`${value}-01`) : c.key === 'channel' ? label(`channel.${value}`, String(value)) : coded[c.key]?.includes(String(value)) ? label(`build.value.${value}`, String(value)) : String(value);
  };
  const isNumber = (c: ReportColumn) => c.type === 'Number' || c.type === 'Money';
  const [first, second] = r.columns;
  const canDraw = s.groupBy.length === 1 && r.rows.length > 1 && r.rows.length <= 36 && isNumber(second);
  const values = r.rows.map((row) => (row[1] === null ? null : Number(row[1])));
  return (
    <>
      <p className="hint">{s.data === 'People' || s.data === 'Training' ? t('build.asOfToday') : t('build.between', { from: month(r.from), to: month(r.to) })} {t('build.found', { rows: r.total, records: r.records })}</p>
      {canDraw && (first.key === 'month'
        ? <MonthChart title={title(second.key)} months={[...r.rows].sort((a, b) => String(a[0]).localeCompare(String(b[0]))).map((row) => `${row[0]}-01`)} series={[{ name: title(second.key), values: [...r.rows].sort((a, b) => String(a[0]).localeCompare(String(b[0]))).map((row) => (row[1] === null ? null : Number(row[1]))) }]} format={(v) => String(say(v, second))} short={(v) => n(Math.round(v))} />
        : values.every((v) => (v ?? 0) >= 0) && <Bars title={title(second.key)} parts={r.rows.slice(0, 15).map((row) => ({ name: String(say(row[0], first)), value: row[1] === null ? 0 : Number(row[1]) }))} format={(v) => String(say(v, second))} />)}
      <Card>
        {r.rows.length === 0 ? <p className="empty">{t('build.empty')}</p> : (
          <div className="scroll"><table>
            <thead><tr>{r.columns.map((c) => <th key={c.key} className={isNumber(c) ? 'num' : undefined} aria-sort={s.sortBy === c.key ? (s.isDescending ? 'descending' : 'ascending') : undefined}><button className="sort" onClick={() => onSort(c.key)}>{title(c.key)}{s.sortBy === c.key && (s.isDescending ? ' ↓' : ' ↑')}</button></th>)}</tr></thead>
            <tbody>{r.rows.map((row, i) => <tr key={i}>{r.columns.map((c, k) => <td key={c.key} className={isNumber(c) ? 'num' : undefined}>{say(row[k], c)}</td>)}</tr>)}</tbody>
          </table></div>
        )}
        {r.total > r.rows.length && <p className="hint">{t('build.cut', { n: r.rows.length })}</p>}
      </Card>
    </>
  );
}
