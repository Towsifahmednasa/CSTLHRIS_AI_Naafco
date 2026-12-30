import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, useApi, type ActionRow, type Me, type MySurvey, type RecognitionPage, type SuggestionPage, type SuggestionState, type Theme } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Tabs, today, useSave, useSend, type Choice } from '../ui';
import { Cases } from './Cases';
import { Events } from './Events';
import { DueStatus, Progress } from './Training';

const tabs = ['surveys', 'recognition', 'events', 'suggestions', 'cases', 'actions'] as const;
export const themes: Theme[] = ['Work', 'Manager', 'Team', 'Growth', 'Pay', 'Wellbeing', 'Company', 'Other'];

export function Engagement({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const tab = tabs.find((x) => x === params.get('tab')) ?? 'surveys';
  const isHr = me.roles.includes('HrAdmin') || me.roles.includes('HrHead');
  return (
    <Page title={t('engagement')} note={t('engagementNote')}>
      <Tabs names={tabs.map((x) => [x, t(`eng.tab.${x}`)])} current={tab} onChange={(next) => setParams(next === 'surveys' ? {} : { tab: next }, { replace: true })} />
      {tab === 'surveys' && <MySurveys />}
      {tab === 'recognition' && <Recognitions canThank={!!me.employmentId} />}
      {tab === 'events' && <Events canEdit={isHr} />}
      {tab === 'suggestions' && <Suggestions canSend={!!me.employmentId} />}
      {tab === 'cases' && <Cases canRaise={!!me.employmentId} />}
      {tab === 'actions' && <Actions canAdd={isHr} />}
    </Page>
  );
}

function MySurveys() {
  const { t } = useI18n();
  const list = useApi<MySurvey[]>('/engagement/surveys/mine');
  return (
    <Loaded query={list}>{(all) => {
      const [open, shared] = [all.filter((s) => s.state === 'Open'), all.filter((s) => s.state === 'Closed')];
      return (
        <>
          <Card title={t('eng.toAnswer')}>
            {open.length === 0 ? <p className="empty">{t('eng.noSurveys')}</p> : (
              <ul className="requests">
                {open.map((s) => (
                  <li key={s.id}>
                    {s.isAnswered ? <b>{s.title}</b> : <Link to={`/engagement/surveys/${s.id}`}>{s.title}</Link>}
                    <span>{t('lms.questionsN', { n: s.questions })} · {t(s.isAnonymous ? 'eng.anonymous' : 'eng.withName')}</span>
                    {s.isAnswered ? <span className="status good">{t('eng.answered')}</span> : <><DueStatus due={s.to} isLate={false} /><Link className="button primary" to={`/engagement/surveys/${s.id}`}>{t('eng.answer')}</Link></>}
                  </li>
                ))}
              </ul>
            )}
          </Card>
          {shared.length > 0 && <Card title={t('eng.sharedResults')}><ul className="requests">{shared.map((s) => <li key={s.id}><Link to={`/engagement/surveys/${s.id}/results`}>{s.title}</Link></li>)}</ul></Card>}
        </>
      );
    }}</Loaded>
  );
}

function Recognitions({ canThank }: { canThank: boolean }) {
  const { t, time, n } = useI18n();
  const [params, setParams] = useSearchParams();
  const [value, setValue] = useState('');
  const [mine, setMine] = useState(false);
  const [page, setPage] = useState(1);
  const [thanking, setThanking] = useState(canThank && params.has('to'));
  const [removing, setRemoving] = useState<RecognitionPage['items'][number]>();
  const list = useApi<RecognitionPage>(`/engagement/recognitions?${new URLSearchParams({ ...(value && { value }), ...(mine && { mine: 'true' }), page: String(page) })}`);
  const applaud = useSend((id: string) => api.post(`/engagement/recognitions/${id}/applause`, {}));
  const remove = useSave((form) => api.post(`/engagement/recognitions/${removing!.id}/remove`, { why: form.get('why') || null }), () => setRemoving(undefined));
  const close = () => { setThanking(false); setParams({ tab: 'recognition' }, { replace: true }); };
  return (
    <Card title={t('eng.tab.recognition')} actions={canThank && <button className="primary" onClick={() => setThanking(true)}>{t('eng.thank')}</button>}>
      <div className="filters">
        <Field label={t('eng.value')}><select value={value} onChange={(e) => { setValue(e.target.value); setPage(1); }}><option value="">{t('all')}</option>{list.data?.values.map((v) => <option key={v.code} value={v.code}>{v.name}</option>)}</select></Field>
        <label className="check"><input type="checkbox" checked={mine} onChange={(e) => { setMine(e.target.checked); setPage(1); }} />{t('eng.onlyMine')}</label>
      </div>
      <ErrorNote error={applaud.error} />
      <Loaded query={list}>{(p) => p.items.length === 0 ? <p className="empty">{t('eng.noRecognitions')}</p> : (
        <>
          <ul className="feed">
            {p.items.map((r) => (
              <li key={r.id}>
                <p><b>{r.from}</b> <span className="muted">{t('eng.thanks')}</span> <b>{r.to.join(', ')}</b> {r.value && <span className="status info">{r.value}</span>} {!r.isPublic && <span className="status">{t('eng.notPublic')}</span>}</p>
                <p className="long">{r.text}</p>
                <div className="actions">
                  <small>{time(r.at)}</small>
                  <button className="link" aria-pressed={r.haveApplauded} disabled={!canThank || applaud.isPending} onClick={() => applaud.mutate(r.id)}>{t(r.haveApplauded ? 'eng.applauded' : 'eng.applaud')}{r.applause > 0 && ` · ${n(r.applause)}`}</button>
                  {r.canRemove && <button className="link" onClick={() => setRemoving(r)}>{t('remove')}</button>}
                </div>
              </li>
            ))}
          </ul>
          <Pager total={p.total} size={p.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {thanking && list.data && <ThankDialog values={list.data.values} start={params} onClose={close} />}
      {removing && (
        <FormDialog title={t('eng.removeRecognition')} submit={t('remove')} onClose={() => setRemoving(undefined)} error={remove.error} busy={remove.isPending} onSubmit={(form) => remove.mutate(form)}>
          <div className="wide"><Field label={t(removing.isFromMe ? 'eng.reasonIfAny' : 'eng.reason')}><input name="why" maxLength={500} required={!removing.isFromMe} /></Field></div>
        </FormDialog>
      )}
    </Card>
  );
}

function ThankDialog({ values, start, onClose }: { values: RecognitionPage['values']; start: URLSearchParams; onClose: () => void }) {
  const { t } = useI18n();
  const [people, setPeople] = useState<Choice[]>(start.get('to') ? [{ id: start.get('to')!, name: start.get('name') ?? '–' }] : []);
  const save = useSave((form) => api.post('/engagement/recognitions', { employmentIds: people.map((p) => p.id), valueCode: form.get('value'), text: form.get('text'), isPublic: form.has('isPublic') }), onClose);
  return (
    <FormDialog title={t('eng.thank')} submit={t('send')} onClose={onClose} error={save.error} busy={save.isPending || people.length === 0} onSubmit={(form) => save.mutate(form)}>
      <div className="wide"><PeopleList label={t('eng.whom')} value={people} onChange={setPeople} /></div>
      <fieldset className="wide choices"><legend>{t('eng.valueShown')}</legend>{values.map((v) => <label key={v.code}><input type="radio" name="value" value={v.code} required defaultChecked={start.get('value') === v.code} />{v.name}</label>)}</fieldset>
      <div className="wide"><Field label={t('eng.whatFor')}><textarea name="text" required maxLength={1000} defaultValue={start.get('text') ?? ''} /></Field></div>
      <div className="wide"><Check name="isPublic" on>{t('eng.public')}</Check></div>
    </FormDialog>
  );
}

/** Several colleagues, one after the other. */
export function PeopleList({ label, value, onChange }: { label: string; value: Choice[]; onChange: (value: Choice[]) => void }) {
  const { t } = useI18n();
  return (
    <>
      <PersonPicker label={label} value={null} onChange={(p) => p && !value.some((v) => v.id === p.id) && onChange([...value, p])} />
      {value.length > 0 && <ul className="chips">{value.map((p) => <li key={p.id}>{p.name} <button type="button" className="link" aria-label={`${t('remove')}: ${p.name}`} onClick={() => onChange(value.filter((v) => v.id !== p.id))}>×</button></li>)}</ul>}
    </>
  );
}

const suggestionStates: SuggestionState[] = ['New', 'Reviewing', 'Planned', 'Done', 'Declined'];
const suggestionTones: Record<SuggestionState, string> = { New: 'wait', Reviewing: 'wait', Planned: 'info', Done: 'good', Declined: '' };
type Idea = SuggestionPage['items'][number];

function Suggestions({ canSend }: { canSend: boolean }) {
  const { t, date, n } = useI18n();
  const [params, setParams] = useSearchParams();
  const [filter, setFilter] = useState({ state: '', subject: '', popular: '' });
  const [page, setPage] = useState(1);
  const [sending, setSending] = useState(canSend && params.has('title'));
  const [answering, setAnswering] = useState<Idea>();
  const [acting, setActing] = useState<Idea>();
  const set = (next: Partial<typeof filter>) => { setFilter({ ...filter, ...next }); setPage(1); };
  const list = useApi<SuggestionPage>(`/engagement/suggestions?${new URLSearchParams({ ...Object.fromEntries(Object.entries(filter).filter(([, v]) => v)), page: String(page) })}`);
  const vote = useSend((id: string) => api.post(`/engagement/suggestions/${id}/vote`, {}));
  const send = useSave((form) => api.post('/engagement/suggestions', { subjectCode: form.get('subject'), title: form.get('title'), text: form.get('text'), isAnonymous: form.has('isAnonymous') }), () => close());
  const answer = useSave((form) => api.put(`/engagement/suggestions/${answering!.id}`, { state: form.get('state'), answer: form.get('answer') || null, isPublished: form.has('isPublished') }), () => setAnswering(undefined));
  const close = () => { setSending(false); send.reset(); setParams({ tab: 'suggestions' }, { replace: true }); };
  return (
    <Card title={t('eng.tab.suggestions')} actions={canSend && <button className="primary" onClick={() => setSending(true)}>{t('eng.suggest')}</button>}>
      <div className="filters">
        <Field label={t('eng.subject')}><select value={filter.subject} onChange={(e) => set({ subject: e.target.value })}><option value="">{t('all')}</option>{list.data?.subjects.map((s) => <option key={s.code} value={s.code}>{s.name}</option>)}</select></Field>
        <Field label={t('state')}><select value={filter.state} onChange={(e) => set({ state: e.target.value })}><option value="">{t('all')}</option>{suggestionStates.map((s) => <option key={s} value={s}>{t(`eng.suggestion.${s}`)}</option>)}</select></Field>
        <Field label={t('eng.order')}><select value={filter.popular} onChange={(e) => set({ popular: e.target.value })}><option value="">{t('eng.newestFirst')}</option><option value="true">{t('eng.mostVotes')}</option></select></Field>
      </div>
      <ErrorNote error={vote.error} />
      <Loaded query={list}>{(p) => p.items.length === 0 ? <p className="empty">{t('eng.noSuggestions')}</p> : (
        <>
          <ul className="feed">
            {p.items.map((s) => (
              <li key={s.id}>
                <p><b>{s.title}</b> <span className={`status ${suggestionTones[s.state]}`}>{t(`eng.suggestion.${s.state}`)}</span> {!s.isPublished && <span className="status">{t('eng.notPublished')}</span>}</p>
                <small>{s.subject} · {s.author ?? t('eng.withoutName')} · {date(s.on)}</small>
                <p className="long">{s.text}</p>
                {s.answer && <blockquote><small>{s.answeredBy} · {date(s.answeredOn!)}</small><p className="long">{s.answer}</p></blockquote>}
                <div className="actions">
                  {s.isPublished && <button className="link" aria-pressed={s.haveVoted} disabled={!canSend || vote.isPending} onClick={() => vote.mutate(s.id)}>{t(s.haveVoted ? 'eng.voted' : 'eng.vote')}{s.votes > 0 && ` · ${n(s.votes)}`}</button>}
                  {p.canAnswer && <button className="link" onClick={() => setAnswering(s)}>{t('eng.answerIt')}</button>}
                  {p.canAnswer && <button className="link" onClick={() => setActing(s)}>{t('eng.makeAction')}</button>}
                </div>
              </li>
            ))}
          </ul>
          <Pager total={p.total} size={p.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {sending && list.data && (
        <FormDialog title={t('eng.suggest')} submit={t('send')} onClose={close} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
          <Field label={t('eng.subject')}><select name="subject" required defaultValue=""><option value="" disabled>{t('choose')}</option>{list.data.subjects.map((s) => <option key={s.code} value={s.code}>{s.name}</option>)}</select></Field>
          <Field label={t('eng.shortTitle')}><input name="title" required maxLength={200} defaultValue={params.get('title') ?? ''} /></Field>
          <div className="wide"><Field label={t('eng.yourIdea')}><textarea name="text" required maxLength={4000} defaultValue={params.get('text') ?? ''} /></Field></div>
          {list.data.anonymousSuggestions && <div className="wide"><Check name="isAnonymous">{t('eng.sendWithoutName')}</Check><p className="hint">{t('eng.sendWithoutNameNote')}</p></div>}
          <p className="wide hint">{t('eng.suggestionNote')}</p>
        </FormDialog>
      )}
      {answering && (
        <FormDialog title={answering.title} submit={t('save')} onClose={() => setAnswering(undefined)} error={answer.error} busy={answer.isPending} onSubmit={(form) => answer.mutate(form)}>
          <Field label={t('state')}><select name="state" defaultValue={answering.state}>{suggestionStates.map((s) => <option key={s} value={s}>{t(`eng.suggestion.${s}`)}</option>)}</select></Field>
          <div className="wide"><Field label={t('eng.answerText')}><textarea name="answer" maxLength={2000} defaultValue={answering.answer ?? ''} /></Field></div>
          <div className="wide"><Check name="isPublished" on={answering.isPublished}>{t('eng.publish')}</Check></div>
        </FormDialog>
      )}
      {acting && <ActionDialog source={{ kind: 'Suggestion', id: acting.id, title: acting.title }} onClose={() => setActing(undefined)} />}
    </Card>
  );
}

export function ActionDialog({ action, source, onClose }: { action?: ActionRow; source?: { kind: 'Survey' | 'Suggestion'; id: string; title?: string; text?: string; theme?: Theme }; onClose: () => void }) {
  const { t } = useI18n();
  const [owner, setOwner] = useState<Choice | null>(action ? { id: action.ownerId, name: action.owner } : null);
  const save = useSave((form) => {
    const body = { source: source?.kind ?? action?.source ?? 'None', sourceId: source?.id ?? action?.sourceId ?? null, title: form.get('title'), text: form.get('text') || null, theme: form.get('theme'), ownerId: owner!.id, due: form.get('due'), isPublic: form.has('isPublic') };
    return action ? api.put(`/engagement/actions/${action.id}`, body) : api.post('/engagement/actions', body);
  }, onClose);
  return (
    <FormDialog title={t('eng.action')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || !owner} onSubmit={(form) => save.mutate(form)}>
      <div className="wide"><Field label={t('eng.whatToDo')}><input name="title" required maxLength={200} defaultValue={action?.title ?? source?.title} /></Field></div>
      <div className="wide"><Field label={t('eng.details')}><textarea name="text" maxLength={2000} defaultValue={action?.text ?? source?.text ?? ''} /></Field></div>
      <PersonPicker label={t('eng.owner')} value={owner} onChange={setOwner} />
      <Field label={t('lms.lastDay')}><input name="due" type="date" required min={action?.due && action.due < today() ? action.due : today()} defaultValue={action?.due} /></Field>
      <Field label={t('eng.theme')}><select name="theme" defaultValue={action?.theme ?? source?.theme ?? 'Other'}>{themes.map((x) => <option key={x} value={x}>{t(`eng.theme.${x}`)}</option>)}</select></Field>
      <div className="wide"><Check name="isPublic" on={action?.isPublic ?? true}>{t('eng.actionPublic')}</Check></div>
    </FormDialog>
  );
}

function Actions({ canAdd }: { canAdd: boolean }) {
  const { t, date } = useI18n();
  const [finished, setFinished] = useState(false);
  const [editing, setEditing] = useState<ActionRow | 'new'>();
  const [reporting, setReporting] = useState<ActionRow>();
  const list = useApi<ActionRow[]>(`/engagement/actions?finished=${finished}`);
  const report = useSave((form) => api.post(`/engagement/actions/${reporting!.id}/progress`, { percent: Number(form.get('percent')), state: form.get('state'), note: form.get('note') || null }), () => setReporting(undefined));
  return (
    <Card title={t('eng.tab.actions')} actions={<><button onClick={() => setFinished(!finished)}>{t(finished ? 'eng.showOpen' : 'eng.showFinished')}</button>{canAdd && <button className="primary" onClick={() => setEditing('new')}>{t('eng.newAction')}</button>}</>}>
      <p className="hint">{t('eng.actionsNote')}</p>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('eng.noActions')}</p> : (
        <ul className="feed">
          {all.map((a) => (
            <li key={a.id}>
              <p><b>{a.title}</b> {a.state === 'Open' ? <DueStatus due={a.due} isLate={a.isLate} /> : <span className={`status ${a.state === 'Done' ? 'good' : ''}`}>{t(`eng.actionState.${a.state}`)}</span>}</p>
              <small>{t(`eng.theme.${a.theme}`)} · {a.owner}{a.sourceName && ` · ${t(`eng.source.${a.source as 'Survey' | 'Suggestion'}`, { name: a.sourceName })}`}</small>
              {a.text && <p className="long">{a.text}</p>}
              <div className="actions"><Progress percent={a.percent} />{a.canReport && <button className="link" onClick={() => setReporting(a)}>{t('eng.report')}</button>}{a.canChange && <button className="link" onClick={() => setEditing(a)}>{t('edit')}</button>}</div>
              {a.notes.length > 0 && <details><summary>{t('eng.notesN', { n: a.notes.length })}</summary><ul className="steps">{a.notes.map((x, i) => <li key={i}>{date(x.on)}<span>{x.by} · {t('percent', { n: x.percent })}</span>{x.text && <q>{x.text}</q>}</li>)}</ul></details>}
            </li>
          ))}
        </ul>
      )}</Loaded>
      {editing && <ActionDialog action={editing === 'new' ? undefined : editing} onClose={() => setEditing(undefined)} />}
      {reporting && (
        <FormDialog title={reporting.title} submit={t('save')} onClose={() => setReporting(undefined)} error={report.error} busy={report.isPending} onSubmit={(form) => report.mutate(form)}>
          <Field label={t('eng.percentDone')}><input name="percent" type="number" min={0} max={100} required defaultValue={reporting.percent} /></Field>
          <Field label={t('state')}><select name="state">{(['Open', 'Done', 'Dropped'] as const).map((s) => <option key={s} value={s}>{t(`eng.actionState.${s}`)}</option>)}</select></Field>
          <div className="wide"><Field label={t('note')}><textarea name="note" maxLength={1000} /></Field></div>
        </FormDialog>
      )}
    </Card>
  );
}
