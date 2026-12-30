import { useState } from 'react';
import { api, type Department, type OrgDetail, type Position, type PositionData, type UnitData } from '../api';
import { useI18n } from '../i18n';
import { useKept } from '../Shell';
import { Card, Field, FormDialog, today, useErrorText, useMessage, useSend } from '../ui';

/** Where units and positions would stand, by their id. Null is the top. */
type Moves = Record<string, string | null>;
type Thing = { id: string; name: string; parentId: string | null; isUnit: boolean; people: number; seats: number };

/** Tries another shape of the company without touching the real one, and sends it off with one day for all changes. */
export function OrgDraft({ units, jobs, held }: { units: Department[]; jobs: Position[]; held: Map<string, number> }) {
  const { t, n } = useI18n();
  const [moves, setMoves] = useKept<Moves>('orgDraft', {});
  const [moving, setMoving] = useState<string>();
  const [over, setOver] = useState<string>();
  const [applying, setApplying] = useState(false);
  const openUnits = units.filter((u) => u.isActive);
  const real: Thing[] = [
    ...openUnits.map((u) => ({ id: u.id, name: u.name, parentId: openUnits.some((p) => p.id === u.parentId) ? u.parentId : null, isUnit: true, people: 0, seats: 0 })),
    ...jobs.filter((p) => p.isActive).map((p) => ({ id: p.id, name: p.title, parentId: p.departmentId, isUnit: false, people: held.get(p.id) ?? 0, seats: p.approvedHeadcount })),
  ];
  // What was drafted earlier may have happened, or its unit may be closed by now.
  const isOpen = (id: string | null) => id === null || openUnits.some((u) => u.id === id);
  const changed = real.filter((x) => x.id in moves && moves[x.id] !== x.parentId && isOpen(moves[x.id]));
  const drafted = real.map((x) => (changed.some((c) => c.id === x.id) ? { ...x, parentId: moves[x.id] } : x));
  const nameOf = (id: string | null) => real.find((x) => x.id === id)?.name ?? t('draft.top');
  const isBelow = (id: string | null, top: string): boolean => id !== null && (id === top || isBelow(drafted.find((x) => x.id === id)?.parentId ?? null, top));
  const fits = (thing: Thing, target: string | null) => (target === null ? thing.isUnit : !thing.isUnit || !isBelow(target, thing.id)) && thing.parentId !== target;
  const move = (id: string, target: string | null) => {
    const thing = drafted.find((x) => x.id === id);
    if (thing && fits(thing, target)) setMoves({ ...Object.fromEntries(changed.map((c) => [c.id, moves[c.id]])), [id]: target });
    setMoving(undefined);
    setOver(undefined);
  };
  const back = (id: string) => setMoves(Object.fromEntries(changed.filter((c) => c.id !== id).map((c) => [c.id, moves[c.id]])));
  const totals = (list: Thing[], unit: string): { people: number; seats: number } => list.filter((x) => x.parentId === unit).reduce((sum, x) => {
    const own = x.isUnit ? totals(list, x.id) : x;
    return { people: sum.people + own.people, seats: sum.seats + own.seats };
  }, { people: 0, seats: 0 });
  const rows = openUnits.map((u) => ({ ...u, before: totals(real, u.id), after: totals(drafted, u.id) })).filter((u) => u.before.people !== u.after.people || u.before.seats !== u.after.seats);
  const current = drafted.find((x) => x.id === moving);

  const target = (id: string | null) => ({
    onDragOver: (e: React.DragEvent) => { if (current && fits(current, id)) { e.preventDefault(); e.stopPropagation(); setOver(id ?? 'top'); } },
    onDrop: (e: React.DragEvent) => { e.preventDefault(); e.stopPropagation(); if (moving) move(moving, id); },
  });
  const branch = (parent: string | null) => {
    const below = drafted.filter((x) => x.parentId === parent);
    return below.length === 0 ? null : (
      <ul className="tree">{below.map((x) => (
        <li key={x.id}>
          <span draggable className={['movable', changed.some((c) => c.id === x.id) ? 'moved' : '', over === x.id ? 'over' : '', x.isUnit ? '' : 'seat-box'].join(' ').trim()} {...(x.isUnit ? target(x.id) : {})}
            onDragStart={(e) => { e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', x.name); setMoving(x.id); }} onDragEnd={() => { setMoving(undefined); setOver(undefined); }}>
            {x.name} <b>{n(x.isUnit ? totals(drafted, x.id).people : x.people)}</b>
            <select aria-label={t('draft.moveTo', { name: x.name })} title={t('draft.moveTo', { name: x.name })} value="" onChange={(e) => move(x.id, e.target.value === 'top' ? null : e.target.value)}>
              <option value=""> </option>{fits(x, null) && <option value="top">{t('draft.top')}</option>}{openUnits.filter((u) => fits(x, u.id)).map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}
            </select>
          </span>
          {x.isUnit && branch(x.id)}
        </li>
      ))}</ul>
    );
  };
  return (
    <>
      <p className="hint">{t('draft.note')}</p>
      <div className="columns draft">
        <Card title={t('draft.shape')}>
          {current?.isUnit && <p className={`drop-top${over === 'top' ? ' over' : ''}`} {...target(null)}>{t('draft.dropTop')}</p>}
          {branch(null)}
        </Card>
        <div>
          <Card title={t('draft.changes', { n: changed.length })} actions={changed.length > 0 && <><button className="link" onClick={() => setMoves({})}>{t('draft.clear')}</button><button className="primary" onClick={() => setApplying(true)}>{t('draft.apply')}</button></>}>
            {changed.length === 0 ? <p className="empty">{t('draft.none')}</p> : (
              <ul className="requests">{changed.map((c) => <li key={c.id}><b>{c.name}</b><span>{nameOf(c.parentId)} → {nameOf(moves[c.id])}</span><button className="link" onClick={() => back(c.id)}>{t('draft.back')}</button></li>)}</ul>
            )}
          </Card>
          {rows.length > 0 && (
            <Card title={t('draft.compare')}>
              <div className="scroll"><table>
                <thead><tr><th>{t('department')}</th><th className="num">{t('draft.before')}</th><th className="num">{t('draft.after')}</th><th className="num">{t('difference')}</th></tr></thead>
                <tbody>{rows.map((u) => <tr key={u.id}><td>{u.name}</td>{[u.before, u.after].map((x, i) => <td key={i} className="num">{t('draft.peopleSeats', { n: n(x.people), seats: n(x.seats) })}</td>)}<td className="num">{u.after.people > u.before.people ? '+' : u.after.people < u.before.people ? '−' : ''}{n(Math.abs(u.after.people - u.before.people))}</td></tr>)}</tbody>
              </table></div>
            </Card>
          )}
        </div>
      </div>
      {applying && <ApplyDialog changes={changed.map((c) => ({ ...c, to: moves[c.id] }))} nameOf={nameOf} onClose={(left) => { setMoves(Object.fromEntries(left.map((c) => [c.id, c.to]))); setApplying(false); }} />}
    </>
  );
}

type Change = Thing & { to: string | null };

function ApplyDialog({ changes, nameOf, onClose }: { changes: Change[]; nameOf: (id: string | null) => string; onClose: (left: Change[]) => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const errorText = useErrorText();
  const [list] = useState(changes);
  const send = useSend(async (effectiveFrom: string) => {
    let left: { change: Change; why: string }[] = list.map((change) => ({ change, why: '' }));
    // One move can stand in the way of another until that is done, so what is refused is tried again while anything still succeeds.
    for (;;) {
      const refused: typeof left = [];
      for (const { change } of left) {
        const path = `/organization/${change.isUnit ? 'departments' : 'positions'}/${change.id}`;
        try {
          const { data } = await api.get<OrgDetail<UnitData | PositionData>>(path);
          await api.post(`${path}/changes`, { data: { ...data, [change.isUnit ? 'parentId' : 'departmentId']: change.to }, effectiveFrom });
        } catch (error) { refused.push({ change, why: errorText(error) }); }
      }
      if (refused.length === 0 || refused.length === left.length) return refused;
      left = refused;
    }
  }, (refused) => { if (refused.length < list.length) message(t('draft.done', { n: list.length - refused.length })); if (refused.length === 0) onClose([]); });
  const refused = send.data;
  return (
    <FormDialog title={t('draft.apply')} submit={refused ? undefined : t('draft.apply')} onClose={() => onClose(refused ? refused.map((r) => r.change) : list)} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(String(form.get('from')))}>
      {refused ? <><p className="wide">{t('draft.refused', { n: refused.length })}</p><ul className="requests wide">{refused.map((r) => <li key={r.change.id}><b>{r.change.name}</b><span className="error">{r.why}</span></li>)}</ul></> : <>
        <ul className="requests wide">{list.map((c) => <li key={c.id}><b>{c.name}</b><span>{nameOf(c.parentId)} → {nameOf(c.to)}</span></li>)}</ul>
        <Field label={t('effectiveDate')}><input name="from" type="date" required min={today()} defaultValue={today()} /></Field>
        <p className="wide hint">{t('draft.applyNote')}</p>
      </>}
    </FormDialog>
  );
}
