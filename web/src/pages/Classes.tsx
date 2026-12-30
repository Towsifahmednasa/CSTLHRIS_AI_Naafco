import { useState } from 'react';
import { api, useApi } from '../api';
import { useI18n } from '../i18n';
import { MoreInputs, readMore, useMoreFacts } from '../more';
import { Card, ErrorNote, Field, FormDialog, Loaded, PersonPicker, useSave, useSend, type Choice } from '../ui';

type Seat = 'Yes' | 'No' | 'Waiting';
type ClassInfo = { id: string; starts: string; ends: string; place: string; link: string | null; trainer: string | null; contact: string | null; bring: string | null; seats: number | null; taken: number; hasBegun: boolean };
type ClassRow = ClassInfo & { isCancelled: boolean; cancelledWhy: string | null; people: { employmentId: string; name: string; state: Seat; hasCome: boolean | null }[] };
type MyClass = ClassInfo & { mine: Seat | null; hasCome: boolean | null };

const tones: Record<Seat, string> = { Yes: 'good', No: '', Waiting: 'wait' };

function When({ c }: { c: ClassInfo }) {
  const { t, time, clock } = useI18n();
  const more = useMoreFacts();
  const sameDay = c.starts.slice(0, 10) === c.ends.slice(0, 10);
  return <><b>{time(c.starts)} – {sameDay ? clock(c.ends) : time(c.ends)}</b><span>{c.place}{c.trainer && ` · ${t('class.trainerIs', { name: c.trainer })}`} · {c.seats ? t('class.takenOf', { n: c.taken, of: c.seats }) : t('class.takenN', { n: c.taken })}</span>{more('classMore', c).map(([name, value]) => <span key={name}>{name}: {value}</span>)}</>;
}

/** What somebody who learns sees: when they can come, and their own seat. */
export function MyClasses({ enrolment, isOpen }: { enrolment: string; isOpen: boolean }) {
  const { t } = useI18n();
  const list = useApi<MyClass[]>(`/training/learn/${enrolment}/classes`);
  const seat = useSend((x: { id: string; comes: boolean }) => api.post(`/training/classes/${x.id}/seat`, { comes: x.comes }));
  if (!list.data?.length) return null;
  return (
    <Card title={t('class.title')}>
      <p className="hint">{t('class.myNote')}</p>
      <ErrorNote error={seat.error} />
      <ul className="requests">
        {list.data.map((c) => (
          <li key={c.id}>
            <When c={c} />
            {c.link && <a href={c.link} target="_blank" rel="noreferrer">{t('class.join')}</a>}
            {c.mine && c.mine !== 'No' && <span className={`status ${tones[c.mine]}`}>{t(c.hasCome ? 'class.came' : `class.seat.${c.mine}`)}</span>}
            {!c.hasBegun && (c.mine === 'Yes' || c.mine === 'Waiting'
              ? <button disabled={seat.isPending} onClick={() => seat.mutate({ id: c.id, comes: false })}>{t('class.giveBack')}</button>
              : isOpen && <button className="primary" disabled={seat.isPending} onClick={() => seat.mutate({ id: c.id, comes: true })}>{t(c.seats && c.taken >= c.seats ? 'class.wait' : 'class.take')}</button>)}
          </li>
        ))}
      </ul>
    </Card>
  );
}

export function Classes({ courseId, canAdd }: { courseId: string; canAdd: boolean }) {
  const { t } = useI18n();
  const [open, setOpen] = useState<{ what: 'add' | 'edit' | 'cancel' | 'put' | 'present'; id?: string }>();
  const list = useApi<ClassRow[]>(`/training/courses/${courseId}/classes`);
  const close = () => setOpen(undefined);
  const row = list.data?.find((c) => c.id === open?.id);
  return (
    <Card title={t('class.title')} actions={canAdd && <button onClick={() => setOpen({ what: 'add' })}>{t('class.new')}</button>}>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('class.none')}</p> : (
        <ul className="requests">
          {all.map((c) => (
            <li key={c.id}>
              <When c={c} />
              {c.isCancelled ? <span className="status bad">{t('Cancelled')}: {c.cancelledWhy}</span> : c.hasBegun
                ? <button onClick={() => setOpen({ what: 'present', id: c.id })}>{t('class.present')}</button>
                : <><button className="link" onClick={() => setOpen({ what: 'put', id: c.id })}>{t('class.people')}</button><button className="link" onClick={() => setOpen({ what: 'edit', id: c.id })}>{t('edit')}</button><button className="link" onClick={() => setOpen({ what: 'cancel', id: c.id })}>{t('class.cancel')}</button></>}
            </li>
          ))}
        </ul>
      )}</Loaded>
      {open?.what === 'add' && <ClassDialog path={`/training/courses/${courseId}/classes`} onClose={close} />}
      {open?.what === 'edit' && row && <ClassDialog path={`/training/classes/${row.id}`} data={row} onClose={close} />}
      {open?.what === 'cancel' && row && <CancelDialog id={row.id} onClose={close} />}
      {open?.what === 'put' && row && <PutDialog row={row} onClose={close} />}
      {open?.what === 'present' && row && <PresentDialog row={row} onClose={close} />}
    </Card>
  );
}

function ClassDialog({ path, data: d, onClose }: { path: string; data?: ClassRow; onClose: () => void }) {
  const { t } = useI18n();
  const save = useSave((form) => {
    const body = { starts: form.get('starts'), ends: form.get('ends'), place: form.get('place'), link: form.get('link') || null, trainer: form.get('trainer') || null, seats: form.get('seats') ? Number(form.get('seats')) : null, ...readMore('classMore', form) };
    return d ? api.put(path, body) : api.post(path, body);
  }, onClose);
  return (
    <FormDialog title={t(d ? 'class.edit' : 'class.new')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('eng.starts')}><input name="starts" type="datetime-local" required defaultValue={d?.starts.slice(0, 16)} /></Field>
      <Field label={t('eng.ends')}><input name="ends" type="datetime-local" required defaultValue={d?.ends.slice(0, 16)} /></Field>
      <Field label={t('eng.place')}><input name="place" required maxLength={200} defaultValue={d?.place} /></Field>
      <Field label={t('class.trainer')}><input name="trainer" maxLength={200} defaultValue={d?.trainer ?? ''} /></Field>
      <Field label={t('eng.seats')}><input name="seats" type="number" min={1} max={10000} defaultValue={d?.seats ?? ''} placeholder={t('eng.noLimit')} /></Field>
      <Field label={t('eng.link')}><input name="link" type="url" maxLength={500} defaultValue={d?.link ?? ''} placeholder="https://" /></Field>
      <MoreInputs form="classMore" start={d} />
      <p className="hint wide">{t('class.note')}</p>
    </FormDialog>
  );
}

function CancelDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const { t } = useI18n();
  const cancel = useSave((form) => api.post(`/training/classes/${id}/cancel`, { why: form.get('why') }), onClose);
  return (
    <FormDialog title={t('class.cancel')} submit={t('class.cancel')} onClose={onClose} error={cancel.error} busy={cancel.isPending} onSubmit={(form) => cancel.mutate(form)}>
      <div className="wide"><Field label={t('eng.reason')}><input name="why" required maxLength={200} /></Field><p className="hint">{t('eng.cancelNote')}</p></div>
    </FormDialog>
  );
}

function PutDialog({ row, onClose }: { row: ClassRow; onClose: () => void }) {
  const { t } = useI18n();
  const [person, setPerson] = useState<Choice | null>(null);
  const put = useSend((id: string) => api.post(`/training/classes/${row.id}/people`, { employmentId: id }), () => setPerson(null));
  return (
    <FormDialog title={t('class.people')} submit={t('class.put')} onClose={onClose} error={put.error} busy={put.isPending || !person} onSubmit={() => person && put.mutate(person.id)}>
      <div className="wide">
        <PersonPicker label={t('class.person')} value={person} onChange={setPerson} />
        <p className="hint">{t('class.putNote')}</p>
        {row.people.length === 0 ? <p className="empty">{t('class.nobody')}</p> : <ul className="requests">{row.people.map((p) => <li key={p.employmentId}><b>{p.name}</b><span className={`status ${tones[p.state]}`}>{t(`class.seat.${p.state}`)}</span></li>)}</ul>}
      </div>
    </FormDialog>
  );
}

function PresentDialog({ row, onClose }: { row: ClassRow; onClose: () => void }) {
  const { t } = useI18n();
  const [more, setMore] = useState<Choice[]>([]);
  const present = useSave((form) => api.post(`/training/classes/${row.id}/present`, { employmentIds: form.getAll('came') }), onClose);
  const people = [...row.people.map((p) => ({ id: p.employmentId, name: p.name, on: p.hasCome ?? p.state === 'Yes', fixed: p.hasCome === true })), ...more.map((p) => ({ id: p.id, name: p.name, on: true, fixed: false }))];
  return (
    <FormDialog title={t('class.present')} submit={t('save')} onClose={onClose} error={present.error} busy={present.isPending} onSubmit={(form) => present.mutate(form)}>
      <div className="wide">
        <p className="hint">{t('class.presentNote')}</p>
        <div className="capped">{people.map((p) => <label key={p.id} className="check block"><input type="checkbox" name="came" value={p.id} defaultChecked={p.on} onClick={p.fixed ? (event) => event.preventDefault() : undefined} />{p.name}</label>)}</div>
        <PersonPicker label={t('class.alsoCame')} value={null} onChange={(p) => { if (p && !people.some((x) => x.id === p.id)) setMore([...more, p]); }} />
      </div>
    </FormDialog>
  );
}
