import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, download, useApi, type Me, type Raise, type RaiseBook, type RaiseRow } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, useMoney, useSave, useSend } from '../ui';

/** The yearly raise: managers propose percentages, payroll watches the budget and turns them into salaries. */
export function Raises({ me }: { me: Me }) {
  const { t, date, month } = useI18n();
  const book = useApi<RaiseBook>('/raises');
  const [chosen, setChosen] = useState('');
  const [editing, setEditing] = useState<Raise | 'new'>();
  const [sees, canEdit] = [me.roles.some((r) => r === 'Payroll' || r === 'HrHead'), me.roles.includes('Payroll')];
  return (
    <Page title={t('raise.title')} note={t(sees ? 'raise.note' : 'raise.managerNote')} actions={canEdit && !book.data?.rounds.some((r) => r.state !== 'Sent') && <button className="primary" onClick={() => setEditing('new')}>{t('raise.new')}</button>}>
      <Loaded query={book}>{(b) => {
        const round = b.rounds.find((r) => r.id === chosen) ?? b.rounds[0];
        if (!round) return <Card><p className="empty">{t(canEdit ? 'raise.none' : 'raise.noneYet')}</p></Card>;
        return (
          <>
            <div className="filters">
              <Field label={t('raise.round')}><select value={round.id} onChange={(e) => setChosen(e.target.value)}>{b.rounds.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}</select></Field>
              <span className={`status ${round.request === 'Approved' ? 'good' : 'wait'}`}>{round.request === 'Approved' ? t('raise.approved') : round.request && round.request !== 'Pending' ? t('raise.back') : t(`raise.state.${round.state}`)}</span>
            </div>
            <Card title={round.name} actions={canEdit && round.state !== 'Sent' && <button onClick={() => setEditing(round)}>{t('edit')}</button>}>
              <Facts items={[[t('raise.from'), month(round.from)], [t('raise.due'), date(round.due)], [t('raise.budget'), t('raise.percentOf', { n: round.budgetPercent })], [t('raise.ratingsFrom'), b.cycle ?? t('raise.noRatings')]]} />
            </Card>
            <People key={round.id} round={round} sees={sees} canEdit={canEdit} />
          </>
        );
      }}</Loaded>
      {editing && book.data && <RoundDialog book={book.data} round={editing === 'new' ? undefined : editing} onClose={() => setEditing(undefined)} />}
    </Page>
  );
}

type Typed = Record<string, { percent: string; note: string }>;

function People({ round, sees, canEdit }: { round: Raise; sees: boolean; canEdit: boolean }) {
  const { t, n } = useI18n();
  const money = useMoney();
  const people = useApi<RaiseRow[]>(`/raises/${round.id}/people`);
  const [typed, setTyped] = useState<Typed>({});
  const [search, setSearch] = useState('');
  const cameBack = round.request !== null && round.request !== 'Pending' && round.request !== 'Approved';
  const isOpen = round.state === 'Proposing' || (canEdit && (round.state === 'Checking' || cameBack));
  const save = useSave(() => api.put(`/raises/${round.id}/people`, Object.entries(typed).map(([employmentId, v]) => ({ employmentId, percent: v.percent === '' ? null : Number(v.percent), note: v.note || null }))), () => setTyped({}));
  const move = useSend((state: Raise['state']) => api.post(`/raises/${round.id}/state`, { state }));
  const send = useSave(() => api.post(`/raises/${round.id}/submit`, {}));
  const isTyped = Object.keys(typed).length > 0;
  return (
    <Loaded query={people}>{(rows) => {
      const paid = rows.filter((r) => r.gross !== null);
      const [now, more] = [paid.reduce((s, r) => s + r.gross!, 0), paid.reduce((s, r) => s + (r.newGross ?? r.gross!) - r.gross!, 0)];
      const budget = now * round.budgetPercent / 100;
      const departments = [...new Set(paid.map((r) => r.department))].map((name) => {
        const own = paid.filter((r) => r.department === name);
        const gross = own.reduce((s, r) => s + r.gross!, 0);
        const plus = own.reduce((s, r) => s + (r.newGross ?? r.gross!) - r.gross!, 0);
        return { name, people: own.length, done: own.filter((r) => r.percent !== null).length, gross, plus, percent: gross ? plus / gross * 100 : 0 };
      });
      const shown = rows.filter((r) => `${r.employeeNo} ${r.name} ${r.department} ${r.position}`.toLowerCase().includes(search.trim().toLowerCase()));
      return (
        <>
          {sees && paid.length > 0 && (
            <Card title={t('raise.use')}>
              <Facts items={[[t('raise.now'), money(now)], [t('raise.budgetIs'), money(budget)], [t('raise.used'), `${money(more)} (${n(Math.round(more / (now || 1) * 1000) / 10)}%)`],
                [t('raise.left'), <span className={budget < more ? 'status bad' : 'status good'}>{money(budget - more)}</span>]]} />
              <div className="scroll"><table>
                <thead><tr><th>{t('department')}</th><th className="num">{t('raise.people')}</th><th className="num">{t('raise.proposed')}</th><th className="num">{t('raise.now')}</th><th className="num">{t('raise.more')}</th><th className="num">%</th></tr></thead>
                <tbody>{departments.map((d) => <tr key={d.name}><td>{d.name}</td><td className="num">{n(d.people)}</td><td className="num">{n(d.done)}</td><td className="num">{money(d.gross)}</td><td className="num">{money(d.plus)}</td>
                  <td className="num"><span className={d.percent > round.budgetPercent ? 'status bad' : undefined}>{n(Math.round(d.percent * 10) / 10)}</span></td></tr>)}</tbody>
              </table></div>
            </Card>
          )}
          <Card title={t(sees ? 'everybody' : 'myTeam')} actions={sees && <button onClick={() => download(`/raises/${round.id}/people.xlsx`, 'raises.xlsx')}>{t('excel')}</button>}>
            <div className="filters"><Field label={t('searchList')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field></div>
            <div className="scroll"><table>
              <thead><tr><th>{t('employee')}</th><th>{t('raise.rating')}</th><th>{t('raise.usual')}</th>{sees && <th className="num">{t('raise.now')}</th>}<th>%</th><th>{t('raise.reason')}</th>{sees && <><th className="num">{t('raise.newGross')}</th><th>{t('raise.band')}</th></>}</tr></thead>
              <tbody>{shown.map((r) => {
                const value = typed[r.employmentId] ?? { percent: r.percent === null ? '' : String(r.percent), note: r.note ?? '' };
                const set = (part: Partial<typeof value>) => setTyped({ ...typed, [r.employmentId]: { ...value, ...part } });
                const canType = isOpen && !r.isMe && r.hasSalary && !r.isTooNew && (canEdit || !sees);
                const off = value.percent !== '' && ((r.most !== null && Number(value.percent) > r.most) || (r.least !== null && Number(value.percent) < r.least));
                return (
                  <tr key={r.employmentId}><td><b>{r.name}</b><br /><small>{r.employeeNo} · {r.position} · {r.department}</small></td><td>{r.ratingName ?? '–'}</td><td>{r.least === null ? '–' : `${n(r.least)}–${n(r.most!)}%`}</td>
                    {sees && <td className="num">{r.gross === null ? '–' : money(r.gross)}</td>}
                    <td>{canType ? <input type="number" className="short" min={0} max={100} step={0.01} value={value.percent} onChange={(e) => set({ percent: e.target.value })} aria-label={`${r.name} %`} />
                      : r.isMe ? t('raise.own') : !r.hasSalary ? t('raise.noSalary') : r.isTooNew ? t('raise.tooNew') : r.percent === null ? '–' : `${n(r.percent)}%`}</td>
                    <td>{canType ? <input maxLength={200} required={off} value={value.note} placeholder={off ? t('raise.why') : ''} onChange={(e) => set({ note: e.target.value })} aria-label={`${r.name}: ${t('raise.reason')}`} /> : r.note}{r.byName && <><br /><small>{r.byName}</small></>}</td>
                    {sees && <><td className="num">{r.newGross === null ? '–' : money(r.newGross)}</td><td>{r.lowest === null ? '–' : <span className={r.newGross !== null && (r.newGross > r.highest! || r.newGross < r.lowest) ? 'status bad' : undefined}>{n(r.lowest)}–{n(r.highest!)}</span>}</td></>}</tr>
                );
              })}</tbody>
            </table></div>
            {sees && <p className="hint">{t('raise.afterSave')}</p>}
            <ErrorNote error={save.error ?? move.error ?? send.error} />
            <div className="actions">
              {isOpen && (canEdit || !sees) && <button className="primary" disabled={!isTyped || save.isPending} onClick={() => save.mutate(new FormData())}>{t('save')}</button>}
              {canEdit && round.state === 'Proposing' && <button disabled={isTyped || move.isPending} onClick={() => move.mutate('Checking')}>{t('raise.close')}</button>}
              {canEdit && round.state === 'Checking' && <button disabled={isTyped || move.isPending} onClick={() => move.mutate('Proposing')}>{t('raise.reopen')}</button>}
              {canEdit && (round.state === 'Checking' || cameBack) && <button disabled={isTyped || send.isPending} onClick={() => send.mutate(new FormData())}>{t('raise.send')}</button>}
              {sees && round.requestId && <Link className="button" to={`/approvals/${round.requestId}`}>{t('raise.request')}</Link>}
            </div>
          </Card>
        </>
      );
    }}</Loaded>
  );
}

function RoundDialog({ book, round, onClose }: { book: RaiseBook; round?: Raise; onClose: () => void }) {
  const { t } = useI18n();
  const steps = [...book.scale.map((s) => ({ rating: s.value, name: s.name })).reverse(), { rating: 0, name: t('raise.withoutRating') }];
  const year = new Date().getFullYear() + 1;
  // A start that can be changed: the best get most, the lowest rating gets nothing.
  const usual = (rating: number) => round?.guide.find((g) => g.rating === rating) ?? (round ? undefined : rating === 0 ? { least: 0, most: 5 } : { least: Math.max(0, (rating - 1) * 2), most: (rating - 1) * 3 });
  const save = useSave((form) => {
    const body = {
      name: form.get('name'), from: `${form.get('from')}-01`, due: form.get('due'), budgetPercent: Number(form.get('budget')), roundTo: Number(form.get('roundTo')), minServiceMonths: Number(form.get('service')),
      guide: steps.filter((s) => form.get(`most${s.rating}`) !== '').map((s) => ({ rating: s.rating, least: Number(form.get(`least${s.rating}`) || 0), most: Number(form.get(`most${s.rating}`)) })),
    };
    return round ? api.put(`/raises/${round.id}`, body) : api.post('/raises', body);
  }, onClose);
  return (
    <FormDialog title={t(round ? 'raise.edit' : 'raise.new')} submit={t(round ? 'save' : 'raise.begin')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <div className="wide"><Field label={t('name')}><input name="name" required maxLength={200} defaultValue={round?.name ?? t('raise.nameOf', { year: String(year) })} /></Field></div>
      <Field label={t('raise.from')}><input name="from" type="month" required defaultValue={round?.from.slice(0, 7) ?? `${year}-01`} /></Field>
      <Field label={t('raise.due')}><input name="due" type="date" required defaultValue={round?.due ?? `${year}-01-15`} /></Field>
      <Field label={t('raise.budgetPercent')}><input name="budget" type="number" required min={0} max={100} step={0.01} defaultValue={round?.budgetPercent ?? 8} /></Field>
      <Field label={t('raise.roundTo')}><select name="roundTo" defaultValue={round?.roundTo ?? 100}>{[1, 10, 50, 100, 500, 1000].map((x) => <option key={x} value={x}>{x}</option>)}</select></Field>
      <Field label={t('raise.service')}><input name="service" type="number" required min={0} max={60} defaultValue={round?.minServiceMonths ?? 6} /></Field>
      <fieldset className="wide"><legend>{t('raise.guide')}</legend>
        <table><thead><tr><th>{t('raise.rating')}</th><th>{t('raise.least')}</th><th>{t('raise.most')}</th></tr></thead>
          <tbody>{steps.map((s) => <tr key={s.rating}><td>{s.name}</td><td><input name={`least${s.rating}`} aria-label={`${s.name}: ${t('raise.least')}`} className="short" type="number" min={0} max={100} step={0.01} defaultValue={usual(s.rating)?.least} /></td>
            <td><input name={`most${s.rating}`} aria-label={`${s.name}: ${t('raise.most')}`} className="short" type="number" min={0} max={100} step={0.01} defaultValue={usual(s.rating)?.most} /></td></tr>)}</tbody></table>
        <p className="hint">{t('raise.guideNote')}</p>
      </fieldset>
      {!round && <p className="wide hint">{t('raise.beginNote')}</p>}
    </FormDialog>
  );
}
