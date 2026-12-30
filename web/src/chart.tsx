import { useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import { useI18n } from './i18n';
import { Card } from './ui';

export type Series = { name: string; values: (number | null)[] };

// Told apart also with colour blindness, and by the legend and the table. The first is for a single series.
const colours = ['var(--blue)', '#c87b00'];
const height = 210;
const [top, bottom, end] = [12, 26, 14];

/** Round steps from nought that reach the highest value. */
function ticks(most: number) {
  const rough = Math.max(most, 1) / 4;
  const size = 10 ** Math.floor(Math.log10(rough));
  const step = Math.max([1, 2, 2.5, 5, 10].find((x) => x * size >= rough)! * size, most <= 4 ? 1 : 0);
  return Array.from({ length: Math.ceil(Math.max(most, 1) / step - 1e-9) + 1 }, (_, i) => i * step);
}

/** One measure over months, as a line or as columns. Never two scales in one chart. */
export function MonthChart({ title, note, months, series, format, short = format, kind = 'columns' }: {
  title: string; note?: string; months: string[]; series: Series[]; format: (value: number) => string; short?: (value: number) => string; kind?: 'line' | 'columns';
}) {
  const { t, month, monthShort } = useI18n();
  const box = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(600);
  const [at, setAt] = useState<number>();
  const [table, setTable] = useState(false);
  useEffect(() => {
    if (!box.current) return;
    const watch = new ResizeObserver(([entry]) => setWidth(Math.max(240, entry.contentRect.width)));
    watch.observe(box.current);
    return () => watch.disconnect();
  }, [table]);
  const all = series.flatMap((s) => s.values).filter((v) => v !== null);
  const steps = ticks(Math.max(0, ...all));
  const highest = steps[steps.length - 1];
  const start = Math.max(36, 14 + 7 * Math.max(...steps.map((v) => short(v).length)));
  const band = (width - start - end) / months.length;
  const x = (i: number) => start + band * (i + 0.5);
  const y = (value: number) => top + (height - top - bottom) * (1 - value / highest);
  const every = Math.ceil(48 / band);
  const thick = Math.min(24, (band * 0.7 - 2 * (series.length - 1)) / series.length);
  const say = (value: number | null) => (value === null ? '–' : format(value));
  const find = (event: PointerEvent<SVGSVGElement>) => setAt(Math.min(months.length - 1, Math.max(0, Math.floor((event.clientX - event.currentTarget.getBoundingClientRect().left - start) / band))));
  const move = (event: KeyboardEvent) => {
    const step = { ArrowRight: 1, ArrowLeft: -1 }[event.key];
    if (step) { event.preventDefault(); setAt(Math.min(months.length - 1, Math.max(0, (at ?? (step > 0 ? -1 : months.length)) + step))); }
    if (event.key === 'Escape') setAt(undefined);
  };
  const column = (i: number, s: number, value: number) => {
    const [left, high] = [x(i) - (thick * series.length + 2 * (series.length - 1)) / 2 + s * (thick + 2), y(value)];
    const r = Math.min(4, thick / 2, y(0) - high);
    return `M${left},${y(0)}V${high + r}Q${left},${high} ${left + r},${high}H${left + thick - r}Q${left + thick},${high} ${left + thick},${high + r}V${y(0)}Z`;
  };
  // A month without a figure breaks the line.
  const line = (values: (number | null)[]) => values.map((v, i) => (v === null ? '' : `${i > 0 && values[i - 1] !== null ? 'L' : 'M'}${x(i)},${y(v)}`)).join('');
  return (
    <Card title={title} actions={<button className="link" onClick={() => setTable(!table)}>{t(table ? 'chart.asChart' : 'chart.asTable')}</button>}>
      {note && <p className="hint">{note}</p>}
      {all.length === 0 ? <p className="empty">{t('chart.nothing')}</p> : table ? (
        <div className="scroll"><table>
          <thead><tr><th>{t('month')}</th>{series.map((s) => <th key={s.name} className="num">{s.name}</th>)}</tr></thead>
          <tbody>{months.map((m, i) => <tr key={m}><td>{month(m)}</td>{series.map((s) => <td key={s.name} className="num">{say(s.values[i])}</td>)}</tr>)}</tbody>
        </table></div>
      ) : (
        <>
          {series.length > 1 && <ul className="legend">{series.map((s, i) => <li key={s.name}><i style={{ background: colours[i] }} />{s.name}</li>)}</ul>}
          <div className="chart" ref={box}>
            <svg width={width} height={height} role="img" aria-label={title} tabIndex={0} onPointerMove={find} onPointerDown={find} onPointerLeave={() => setAt(undefined)} onKeyDown={move} onBlur={() => setAt(undefined)}>
              {steps.map((v) => <g key={v}><line x1={start} x2={width - end} y1={y(v)} y2={y(v)} className="grid" /><text x={start - 8} y={y(v) + 4} textAnchor="end">{short(v)}</text></g>)}
              {months.map((m, i) => i % every === 0 && <text key={m} x={x(i)} y={height - 8} textAnchor="middle">{monthShort(m)}</text>)}
              {at !== undefined && kind === 'line' && <line x1={x(at)} x2={x(at)} y1={top} y2={y(0)} className="cross" />}
              {series.map((s, k) => kind === 'line' ? (
                <g key={s.name}>
                  <path d={line(s.values)} fill="none" stroke={colours[k]} strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" />
                  {s.values.map((v, i) => v !== null && (i === at || (s.values[i - 1] ?? null) === null && (s.values[i + 1] ?? null) === null || i === s.values.findLastIndex((z) => z !== null)) && <circle key={i} cx={x(i)} cy={y(v)} r={4.5} fill={colours[k]} stroke="#fff" strokeWidth={2} />)}
                </g>
              ) : (
                <g key={s.name}>{s.values.map((v, i) => v !== null && v > 0 && <path key={i} d={column(i, k, v)} fill={colours[k]} opacity={at === undefined || at === i ? 1 : 0.55} />)}</g>
              ))}
            </svg>
            {at !== undefined && (
              <div className="tip" role="status" style={{ insetInlineStart: Math.min(Math.max(x(at), 90), width - 90) }}>
                <small>{month(months[at])}</small>
                {series.map((s, i) => <p key={s.name}><i style={{ background: colours[i] }} /><b>{say(s.values[at])}</b> {series.length > 1 && s.name}</p>)}
              </div>
            )}
          </div>
        </>
      )}
    </Card>
  );
}

/** Parts of a whole as bars with their number. An empty value was left out because the group is too small. */
export function Bars({ title, parts, format, note }: { title: string; parts: { name: string; value: number | null }[]; format: (value: number) => string; note?: string }) {
  const { t } = useI18n();
  const most = Math.max(1, ...parts.map((p) => p.value ?? 0));
  return (
    <Card title={title}>
      {note && <p className="hint">{note}</p>}
      {parts.length === 0 || parts.every((p) => p.value === 0) ? <p className="empty">{t('chart.nothing')}</p> : (
        <ul className="bars wide-names">{parts.map((p, i) => <li key={i}><span>{p.name}</span><i style={{ inlineSize: `${(100 * (p.value ?? 0)) / most}%` }} /><b>{p.value === null ? t('chart.hidden') : format(p.value)}</b></li>)}</ul>
      )}
    </Card>
  );
}
