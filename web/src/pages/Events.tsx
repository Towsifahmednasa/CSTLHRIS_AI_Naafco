import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { api, download, useApi, type AudienceRule, type Coming, type EventData, type EventDetail, type EventRow, type TrainingSetup } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, useSave, useSend } from '../ui';
import { AudienceForm, isSomebody, nobody } from './Audience';

const tones: Record<Coming, string> = { Yes: 'good', No: '', Waiting: 'wait' };

export function Events({ canEdit }: { canEdit: boolean }) {
  const { t, time } = useI18n();
  const navigate = useNavigate();
  const [past, setPast] = useState(false);
  const [adding, setAdding] = useState(false);
  const list = useApi<EventRow[]>(`/engagement/events?past=${past}`);
  return (
    <Card title={t('eng.tab.events')} actions={<><button onClick={() => setPast(!past)}>{t(past ? 'eng.showAhead' : 'eng.showPast')}</button>{canEdit && <button className="primary" onClick={() => setAdding(true)}>{t('eng.newEvent')}</button>}</>}>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('eng.noEvents')}</p> : (
        <ul className="requests">
          {all.map((e) => (
            <li key={e.id}>
              <Link to={`/engagement/events/${e.id}`}>{e.title}</Link><span>{time(e.starts)} · {e.place}</span><span>{e.seats ? t('eng.comingOf', { n: e.coming, of: e.seats }) : t('eng.comingN', { n: e.coming })}</span>
              {e.isCancelled ? <span className="status bad">{t('Cancelled')}</span> : e.mine ? <span className={`status ${tones[e.mine]}`}>{t(`eng.coming.${e.mine}`)}</span> : !past && e.isMeant && <span className="status info">{t('eng.pleaseAnswer')}</span>}
            </li>
          ))}
        </ul>
      )}</Loaded>
      {adding && <EventDialog onClose={() => setAdding(false)} onSaved={(id) => navigate(`/engagement/events/${id}`)} />}
    </Card>
  );
}

function EventDialog({ id, data: d, onClose, onSaved }: { id?: string; data?: EventData; onClose: () => void; onSaved?: (id: string) => void }) {
  const { t } = useI18n();
  const setup = useApi<TrainingSetup>('/training/setup');
  const [audience, setAudience] = useState<AudienceRule>(d?.audience ?? { ...nobody, everyone: true });
  const text = (form: FormData, key: string) => form.get(key) || null;
  const save = useSave((form) => {
    const body = { title: form.get('title'), titleBn: text(form, 'titleBn'), about: text(form, 'about'), aboutBn: text(form, 'aboutBn'), place: form.get('place'), link: text(form, 'link'), starts: form.get('starts'), ends: form.get('ends'), seats: form.get('seats') ? Number(form.get('seats')) : null, answerBy: text(form, 'answerBy'), audience };
    return id ? api.put<{ id: string }>(`/engagement/events/${id}`, body) : api.post<{ id: string }>('/engagement/events', body);
  }, (r) => { onClose(); onSaved?.(r.id); });
  return (
    <FormDialog title={t(id ? 'eng.event' : 'eng.newEvent')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || !isSomebody(audience)} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('nameEn')}><input name="title" required maxLength={200} defaultValue={d?.title} /></Field>
      <Field label={t('nameBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={d?.titleBn ?? ''} /></Field>
      <Field label={t('eng.starts')}><input name="starts" type="datetime-local" required defaultValue={d?.starts.slice(0, 16)} /></Field>
      <Field label={t('eng.ends')}><input name="ends" type="datetime-local" required defaultValue={d?.ends.slice(0, 16)} /></Field>
      <Field label={t('eng.place')}><input name="place" required maxLength={200} defaultValue={d?.place} /></Field>
      <Field label={t('eng.link')}><input name="link" type="url" maxLength={500} defaultValue={d?.link ?? ''} placeholder="https://" /></Field>
      <Field label={t('eng.seats')}><input name="seats" type="number" min={1} max={100000} defaultValue={d?.seats ?? ''} placeholder={t('eng.noLimit')} /></Field>
      <Field label={t('eng.answerBy')}><input name="answerBy" type="date" defaultValue={d?.answerBy ?? ''} /></Field>
      <div className="wide"><Field label={t('lms.aboutEn')}><textarea name="about" maxLength={4000} defaultValue={d?.about ?? ''} /></Field></div>
      <div className="wide"><Field label={t('lms.aboutBn')}><textarea name="aboutBn" lang="bn" maxLength={4000} defaultValue={d?.aboutBn ?? ''} /></Field></div>
      <Loaded query={setup}>{(s) => <AudienceForm value={audience} onChange={setAudience} setup={s} />}</Loaded>
    </FormDialog>
  );
}

export function EventPage() {
  const { id } = useParams();
  const { t, time, date, n } = useI18n();
  const [open, setOpen] = useState<'edit' | 'cancel' | 'present'>();
  const event = useApi<EventDetail>(`/engagement/events/${id}`);
  const answer = useSend((comes: boolean) => api.post(`/engagement/events/${id}/answer`, { comes }));
  const cancel = useSave((form) => api.post(`/engagement/events/${id}/cancel`, { why: form.get('why') }), () => setOpen(undefined));
  const present = useSave((form) => api.post(`/engagement/events/${id}/present`, { employmentIds: form.getAll('came') }), () => setOpen(undefined));
  return (
    <Loaded query={event}>{(e) => (
      <Page title={e.title} note={`${time(e.starts)} – ${time(e.ends)}`} actions={<><Link to="/engagement?tab=events">{t('eng.toEvents')}</Link>{e.data && !e.isCancelled && !e.hasBegun && <><button onClick={() => setOpen('edit')}>{t('edit')}</button><button className="danger" onClick={() => setOpen('cancel')}>{t('eng.cancelEvent')}</button></>}</>}>
        {e.isCancelled && <p className="notice">{t('eng.cancelledBecause', { why: e.cancelledWhy! })}</p>}
        <Card>
          {e.about && <p className="long bar-above">{e.about}</p>}
          <Facts items={[[t('eng.place'), e.place], [t('eng.link'), e.link && <a href={e.link} target="_blank" rel="noreferrer">{e.link}</a>], [t('eng.seats'), e.seats ? n(e.seats) : t('eng.noLimit')], [t('eng.answerBy'), e.answerBy && date(e.answerBy)], [t('eng.coming.Yes'), n(e.coming)], [t('eng.coming.Waiting'), n(e.waiting)]]} />
          {e.canAnswer && (
            <div className="actions end">
              {e.mine && <span className={`status ${tones[e.mine]}`}>{t(`eng.mine.${e.mine}`)}</span>}
              {e.mine !== 'No' && <button disabled={answer.isPending} onClick={() => answer.mutate(false)}>{t('eng.iCannot')}</button>}
              {(!e.mine || e.mine === 'No') && <button className="primary" disabled={answer.isPending || !e.canSayYes} onClick={() => answer.mutate(true)}>{t(e.seats && e.coming >= e.seats ? 'eng.waitForSeat' : 'eng.iCome')}</button>}
            </div>
          )}
          <ErrorNote error={answer.error} />
        </Card>
        {e.people && (
          <Card title={t('eng.whoComes')} actions={<>{e.hasBegun && !e.isCancelled && <button className="primary" onClick={() => setOpen('present')}>{t('eng.noteWhoCame')}</button>}<button onClick={() => download(`/engagement/events/${id}/people.xlsx`, 'event.xlsx')}>{t('excel')}</button></>}>
            {e.people.length === 0 ? <p className="empty">{t('eng.nobodyAnswered')}</p> : (
              <ul className="requests">{e.people.map((p) => <li key={p.employmentId}><b>{p.name}</b>{p.hasCome !== null && <span>{t(p.hasCome ? 'eng.came' : 'eng.didNotCome')}</span>}<span className={`status ${tones[p.coming]}`}>{t(`eng.coming.${p.coming}`)}</span></li>)}</ul>
            )}
          </Card>
        )}
        {open === 'edit' && e.data && <EventDialog id={e.id} data={e.data} onClose={() => setOpen(undefined)} />}
        {open === 'cancel' && (
          <FormDialog title={t('eng.cancelEvent')} submit={t('eng.cancelEvent')} onClose={() => setOpen(undefined)} error={cancel.error} busy={cancel.isPending} onSubmit={(form) => cancel.mutate(form)}>
            <div className="wide"><Field label={t('eng.reason')}><input name="why" required maxLength={200} /></Field><p className="hint">{t('eng.cancelNote')}</p></div>
          </FormDialog>
        )}
        {open === 'present' && (
          <FormDialog title={t('eng.noteWhoCame')} submit={t('save')} onClose={() => setOpen(undefined)} error={present.error} busy={present.isPending} onSubmit={(form) => present.mutate(form)}>
            <div className="wide capped">{e.people!.map((p) => <label key={p.employmentId} className="check block"><input type="checkbox" name="came" value={p.employmentId} defaultChecked={p.hasCome ?? p.coming === 'Yes'} />{p.name}</label>)}</div>
          </FormDialog>
        )}
      </Page>
    )}</Loaded>
  );
}
