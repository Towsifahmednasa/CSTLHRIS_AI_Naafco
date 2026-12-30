import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { download, useApi, type Matter, type MatterKind, type Matters as All } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, Loaded, Page, useSend } from '../ui';
import { SavedViews } from '../views';
import { typeNames } from './Approvals';

const daysBetween = (from: string, to: string) => Math.round((Date.parse(to) - Date.parse(from)) / 86_400_000);

/** What a line is about, in words. */
export function useMatterText() {
  const { t, named, month } = useI18n();
  return (m: Matter) => m.kind === 'Approval' ? t(typeNames[m.title as keyof typeof typeNames]) : m.kind === 'Payroll' ? t('matter.payrollOf', { month: month(`${m.title}-01`) }) : m.title ? named(m.title) : t(`matter.${m.kind}`);
}

/** How long something is late, or how long there still is. */
export function DueMark({ due, today }: { due: string; today: string }) {
  const { t } = useI18n();
  const days = daysBetween(today, due);
  return <span className={`status ${days < 0 ? 'bad' : days <= 7 ? 'wait' : ''}`}>{days < 0 ? t('matter.late', { n: -days }) : days === 0 ? t('matter.today') : t('matter.in', { n: days })}</span>;
}

/** Late and coming work of all modules in one list. */
export function Matters() {
  const { t, n, date, named, label } = useI18n();
  const [params, setParams] = useSearchParams();
  const [days, kind, only] = [params.get('days') ?? '30', params.get('kind') ?? '', params.get('only') ?? ''];
  const [search, setSearch] = useState('');
  const set = (next: Record<string, string>) => setParams(Object.entries({ days, kind, only, ...next }).filter(([, v]) => v), { replace: true });
  const all = useApi<All>(`/matters?days=${days}`);
  const text = useMatterText();
  const excel = useSend(() => download(`/matters/export.xlsx?days=${days}`, 'open-matters.xlsx'));
  return (
    <Page title={t('matters')} note={t('mattersNote')} actions={<button disabled={excel.isPending} onClick={() => excel.mutate(undefined)}>{t('excel')}</button>}>
      <ErrorNote error={excel.error} />
      <Loaded query={all}>{(m) => {
        const counted = (list: Matter[]) => list.reduce((sum, x) => sum + x.count, 0);
        const week = m.items.filter((x) => x.due >= m.today && daysBetween(m.today, x.due) <= 7);
        const kinds = [...new Set(m.items.map((x) => x.kind))].sort((a, b) => counted(m.items.filter((x) => x.kind === b)) - counted(m.items.filter((x) => x.kind === a)));
        const word = search.trim().toLowerCase();
        const shown = m.items.filter((x) => (!kind || x.kind === kind) && (only !== 'late' || x.due < m.today) && (only !== 'week' || week.includes(x)) && (!word || `${text(x)} ${x.who ?? ''} ${x.owner ?? ''}`.toLowerCase().includes(word)));
        const figure = (key: '' | 'late' | 'week', name: string, value: number, tone = '') => (
          <button className={`card pick ${tone}`} aria-pressed={only === key} onClick={() => set({ only: key })}><span>{name}</span><strong>{n(value)}</strong></button>
        );
        return (
          <>
            <div className="kpis">{figure('late', t('matter.lateOnes'), m.late, m.late > 0 ? 'bad-figure' : '')}{figure('week', t('matter.thisWeek'), counted(week))}{figure('', t('matter.all'), m.total)}</div>
            <Card>
              <div className="filters">
                <Field label={t('searchList')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
                <Field label={t('matter.kind')}><select value={kind} onChange={(e) => set({ kind: e.target.value })}><option value="">{t('all')}</option>{kinds.map((k: MatterKind) => <option key={k} value={k}>{t(`matter.${k}`)} ({n(counted(m.items.filter((x) => x.kind === k)))})</option>)}</select></Field>
                <Field label={t('matter.until')}><select value={days} onChange={(e) => set({ days: e.target.value })}>{[0, 7, 30, 90, 365].map((d) => <option key={d} value={d}>{d === 0 ? t('matter.today') : t('matter.in', { n: d })}</option>)}</select></Field>
              </div>
              <SavedViews list="matters" now={kind || only || days !== '30' ? new URLSearchParams({ days, kind, only }).toString() : ''} onOpen={(filters) => setParams(new URLSearchParams(filters), { replace: true })} />
              {shown.length === 0 ? <p className="empty">{t('matter.none')}</p> : (
                <div className="scroll"><table className="marked-rows">
                  <thead><tr><th>{t('matter.kind')}</th><th>{t('matter.what')}</th><th>{t('employee')}</th><th>{t('waitsFor')}</th><th>{t('matter.due')}</th><th /></tr></thead>
                  <tbody>{shown.map((x, i) => (
                    <tr key={i} className={x.due < m.today ? 'late' : daysBetween(m.today, x.due) <= 7 ? 'soon' : undefined}>
                      <td>{t(`matter.${x.kind}`)}</td><td><Link to={x.link}>{text(x)}</Link>{x.count > 1 && <small> · {t('matter.times', { n: x.count })}</small>}</td>
                      <td>{x.who ? <bdi>{named(x.who)}</bdi> : '–'}</td><td>{x.owner ? label(x.owner, x.owner) : t('matter.you')}</td><td>{date(x.due)}</td><td><DueMark due={x.due} today={m.today} /></td>
                    </tr>
                  ))}</tbody>
                </table></div>
              )}
            </Card>
          </>
        );
      }}</Loaded>
    </Page>
  );
}
