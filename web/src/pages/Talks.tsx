import { useState } from 'react';
import { api, useApi, type Talk, type TalkBook } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, ErrorNote, Field, FormDialog, Loaded, today, useSave, useSend } from '../ui';

/** Notes of the regular talks between a manager and the people of the team. */
export function Talks() {
  const { t, date } = useI18n();
  const book = useApi<TalkBook>('/performance/talks');
  const [editing, setEditing] = useState<Talk | string>();
  const [answering, setAnswering] = useState<Talk>();
  const [person, setPerson] = useState('');
  const step = useSend(({ id, index, isDone }: { id: string; index: number; isDone: boolean }) => api.post(`/performance/talks/${id}/step`, { index, isDone }));
  const answer = useSave((form) => api.post(`/performance/talks/${answering!.id}/answer`, { answer: form.get('answer') || null }), () => setAnswering(undefined));
  return (
    <Loaded query={book}>{(b) => (
      <>
        {b.team.length > 0 && (
          <Card title={t('talk.team')}>
            <ul className="requests">{b.team.map((p) => <li key={p.id}><div><b>{p.name}</b><small>{p.last ? t('talk.last', { date: date(p.last) }) : t('talk.never')}</small></div><button onClick={() => setEditing(p.id)}>{t('talk.new')}</button></li>)}</ul>
          </Card>
        )}
        <Card title={t('talk.title')}>
          <p className="hint">{t('talk.note')}</p>
          {b.team.length > 0 && <div className="filters"><Field label={t('employee')}><select value={person} onChange={(e) => setPerson(e.target.value)}><option value="">{t('all')}</option>{b.team.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</select></Field></div>}
          <ErrorNote error={step.error} />
          {b.talks.length === 0 ? <p className="empty">{t('talk.none')}</p> : b.talks.filter((x) => !person || x.employmentId === person).map((x) => (
            <article key={x.id} className="talk">
              <header><b>{date(x.on)}</b> · {x.isMine ? t('talk.with', { name: x.leader }) : x.employee}{x.nextOn && <small> · {t('talk.next', { date: date(x.nextOn) })}</small>}
                {x.isMine ? <button className="link" onClick={() => setAnswering(x)}>{t(x.answer ? 'talk.changeAnswer' : 'talk.answer')}</button> : <button className="link" onClick={() => setEditing(x)}>{t('edit')}</button>}</header>
              <p className="lines">{x.text}</p>
              {x.steps.map((s, i) => <label key={i} className="check block"><input type="checkbox" checked={s.isDone} disabled={step.isPending} onChange={(e) => step.mutate({ id: x.id, index: i, isDone: e.target.checked })} />{s.what}</label>)}
              {x.answer && <p className="lines"><b>{x.employee}:</b> {x.answer}</p>}
              {x.own && <p className="notice lines"><b>{t('talk.own')}:</b> {x.own}</p>}
            </article>
          ))}
        </Card>
        {editing && <TalkDialog talk={typeof editing === 'string' ? undefined : editing} who={typeof editing === 'string' ? editing : editing.employmentId} name={(typeof editing === 'string' ? b.team.find((p) => p.id === editing)?.name : editing.employee) ?? ''} onClose={() => setEditing(undefined)} />}
        {answering && <FormDialog title={t('talk.answer')} submit={t('save')} onClose={() => setAnswering(undefined)} error={answer.error} busy={answer.isPending} onSubmit={(form) => answer.mutate(form)}>
          <div className="wide"><Field label={t('talk.answer')}><textarea name="answer" rows={4} maxLength={2000} defaultValue={answering.answer ?? ''} /></Field></div></FormDialog>}
      </>
    )}</Loaded>
  );
}

function TalkDialog({ talk, who, name, onClose }: { talk?: Talk; who: string; name: string; onClose: () => void }) {
  const { t } = useI18n();
  const save = useSave((form) => {
    const steps = String(form.get('steps')).split('\n').map((s) => s.trim()).filter(Boolean).map((what) => ({ what, isDone: talk?.steps.find((s) => s.what === what)?.isDone ?? false }));
    const body = { employmentId: who, on: form.get('on'), text: form.get('text'), own: form.get('own') || null, steps, nextOn: form.get('nextOn') || null };
    return talk ? api.put(`/performance/talks/${talk.id}`, body) : api.post('/performance/talks', body);
  }, onClose);
  return (
    <FormDialog title={t('talk.of', { name })} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('talk.on')}><input name="on" type="date" required max={today()} defaultValue={talk?.on ?? today()} /></Field>
      <Field label={t('talk.nextOn')}><input name="nextOn" type="date" defaultValue={talk ? talk.nextOn ?? '' : addDays(today(), 28)} /></Field>
      <div className="wide"><Field label={t('talk.text')}><textarea name="text" required rows={5} maxLength={2000} defaultValue={talk?.text} /></Field></div>
      <div className="wide"><Field label={t('talk.steps')}><textarea name="steps" rows={3} defaultValue={talk?.steps.map((s) => s.what).join('\n')} /></Field></div>
      <div className="wide"><Field label={t('talk.ownLong')}><textarea name="own" rows={2} maxLength={2000} defaultValue={talk?.own ?? ''} /></Field></div>
    </FormDialog>
  );
}
