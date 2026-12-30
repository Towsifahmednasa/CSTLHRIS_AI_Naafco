import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { api, download, useApi, type AskItem, type AskKind, type AudienceRule, type GroupLine, type Me, type SurveyData, type SurveyDetail, type SurveyForm, type SurveyKind, type SurveyMoment, type SurveyResults, type Theme, type TrainingSetup } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, ErrorNote, Field, FormDialog, Loaded, newId, Page, today, useMessage, useSave, useSend } from '../ui';
import { AudienceForm, isSomebody, nobody } from './Audience';
import { ActionDialog, themes } from './Engagement';

export const surveyKinds: SurveyKind[] = ['Pulse', 'Engagement', 'Satisfaction', 'Feedback'];
const askKinds: AskKind[] = ['Scale', 'Recommend', 'YesNo', 'Choice', 'Choices', 'Text'];
type Reply = { number?: number; picked?: string[]; text?: string };
const range = (from: number, to: number) => Array.from({ length: to - from + 1 }, (_, i) => from + i);

/** One person answers. */
export function SurveyPage() {
  const { id } = useParams();
  const { t, date } = useI18n();
  const [replies, setReplies] = useState<Record<string, Reply>>({});
  const form = useApi<SurveyForm>(`/engagement/surveys/${id}/form`);
  const send = useSend(() => api.post(`/engagement/surveys/${id}/answers`, { answers: Object.entries(replies).map(([questionId, r]) => ({ questionId, ...r })) }));
  return (
    <Loaded query={form}>{(s) => (
      <Page title={s.title} note={s.isOpen && !s.isAnswered ? t('until', { date: date(s.to) }) : undefined} actions={<Link to="/engagement">{t('eng.toSurveys')}</Link>}>
        {s.isAnswered || !s.isOpen ? <Card><p className="empty">{t(s.isAnswered ? 'eng.thankYou' : 'eng.surveyOver')}</p></Card> : (
          <form className="survey" onSubmit={(e) => { e.preventDefault(); send.mutate(undefined); }}>
            <Card>
              {s.about && <p className="long bar-above">{s.about}</p>}
              <p className="notice">{s.isAnonymous ? t('eng.anonymousPromise', { n: s.minimumGroup }) : t('eng.namedWarning')}</p>
              <p className="hint">{t('eng.starNote')}</p>
            </Card>
            {s.questions.map((q, i) => <Ask key={q.id} question={q} number={i + 1} reply={replies[q.id] ?? {}} onChange={(r) => setReplies({ ...replies, [q.id]: r })} />)}
            <ErrorNote error={send.error} />
            <div className="actions end"><button className="primary" disabled={send.isPending || s.questions.some((q) => q.isRequired && !isAnswered(replies[q.id]))}>{t('eng.sendAnswers')}</button></div>
          </form>
        )}
      </Page>
    )}</Loaded>
  );
}

const isAnswered = (r?: Reply) => !!r && (r.number !== undefined || !!r.picked?.length || !!r.text?.trim());

function Ask({ question: q, number, reply, onChange }: { question: SurveyForm['questions'][number]; number: number; reply: Reply; onChange: (r: Reply) => void }) {
  const { t, n } = useI18n();
  const numbers = q.kind === 'Scale' ? range(1, 5) : range(0, 10);
  return (
    <fieldset className="card question-card">
      <legend><b>{n(number)}. {q.text}{q.isRequired && ' *'}</b></legend>
      {(q.kind === 'Scale' || q.kind === 'Recommend') && (
        <>
          <div className="scale-choice">{numbers.map((x) => <button key={x} type="button" aria-pressed={reply.number === x} aria-label={q.kind === 'Scale' ? t(`eng.scale.${x as 1 | 2 | 3 | 4 | 5}`) : undefined} onClick={() => onChange({ number: x })}>{n(x)}</button>)}</div>
          <div className="scale-ends"><small>{t(q.kind === 'Scale' ? 'eng.scale.1' : 'eng.notLikely')}</small><small>{t(q.kind === 'Scale' ? 'eng.scale.5' : 'eng.veryLikely')}</small></div>
        </>
      )}
      {q.kind === 'YesNo' && <div className="scale-choice">{[1, 0].map((x) => <button key={x} type="button" aria-pressed={reply.number === x} onClick={() => onChange({ number: x })}>{t(x ? 'yes' : 'no')}</button>)}</div>}
      {(q.kind === 'Choice' || q.kind === 'Choices') && (
        <div className="choices">{q.options!.map((o) => (
          <label key={o.id}><input type={q.kind === 'Choice' ? 'radio' : 'checkbox'} name={q.id} checked={reply.picked?.includes(o.id) ?? false} onChange={(e) => onChange({ picked: q.kind === 'Choice' ? [o.id] : e.target.checked ? [...(reply.picked ?? []), o.id] : reply.picked!.filter((p) => p !== o.id) })} />{o.text}</label>
        ))}</div>
      )}
      {q.kind === 'Text' && <textarea aria-label={q.text} maxLength={4000} value={reply.text ?? ''} onChange={(e) => onChange({ text: e.target.value })} />}
    </fieldset>
  );
}

/** HR writes a survey. It can be changed until it opens. */
export function SurveyEditPage() {
  const { id } = useParams();
  const { t } = useI18n();
  const setup = useApi<TrainingSetup>('/training/setup');
  const isNew = id === 'new';
  const survey = useApi<SurveyDetail>(`/engagement/surveys/${id}`, !isNew);
  if (isNew) return <Loaded query={setup}>{(s) => <Page title={t('eng.newSurvey')} actions={<Link to="/engagement-admin?tab=surveys">{t('eng.toSurveys')}</Link>}><Editor setup={s} /></Page>}</Loaded>;
  return <Loaded query={setup}>{(s) => <Loaded query={survey}>{(d) => <Page title={d.data.title} note={t(`eng.survey.${d.state}`)} actions={<Link to="/engagement-admin?tab=surveys">{t('eng.toSurveys')}</Link>}><Editor key={d.id} setup={s} survey={d} /></Page>}</Loaded>}</Loaded>;
}

function Editor({ setup, survey }: { setup: TrainingSetup; survey?: SurveyDetail }) {
  const { t, n } = useI18n();
  const navigate = useNavigate();
  const message = useMessage();
  const [d, setD] = useState<SurveyData>(survey?.data ?? { title: '', titleBn: null, about: null, aboutBn: null, kind: 'Pulse', isAnonymous: true, questions: [], audience: { ...nobody, everyone: true }, from: today(), to: addDays(today(), 10), repeatMonths: null });
  const [drafting, setDrafting] = useState(false);
  const canEdit = !survey || survey.state === 'Draft' || survey.state === 'Planned';
  const set = (next: Partial<SurveyData>) => setD({ ...d, ...next });
  const setQuestion = (i: number, next: Partial<AskItem>) => set({ questions: d.questions.map((q, x) => (x === i ? { ...q, ...next } : q)) });
  const move = (i: number, by: number) => { const list = [...d.questions]; [list[i], list[i + by]] = [list[i + by], list[i]]; set({ questions: list }); };
  const store = () => (survey ? api.put<{ id: string }>(`/engagement/surveys/${survey.id}`, d) : api.post<{ id: string }>('/engagement/surveys', d));
  const save = useSend(store, (r) => { message(t('saved')); if (!survey) navigate(`/engagement-admin/surveys/${r.id}`, { replace: true }); });
  const release = useSend(async () => { const r = await store(); await api.post(`/engagement/surveys/${r.id}/release`, {}); }, () => { message(t('eng.released')); navigate('/engagement-admin?tab=surveys'); });
  const starter = useSend(() => api.get<AskItem[]>(`/engagement/surveys/starter?kind=${d.kind}${d.moment ? `&moment=${d.moment}` : ''}`), (list) => set({ questions: [...d.questions, ...list.filter((q) => !d.questions.some((x) => x.id === q.id))] }));
  const remove = useSend(() => api.remove(`/engagement/surveys/${survey!.id}`), () => navigate('/engagement-admin?tab=surveys'));
  const draft = useSend((form: FormData) => api.post<AskItem[]>('/engagement/surveys/draft-questions', { about: form.get('about') }), (list) => { set({ questions: [...d.questions, ...list] }); setDrafting(false); });
  const ready = !!d.title.trim() && d.questions.length > 0 && d.questions.every((q) => q.text.trim()) && isSomebody(d.audience);
  const area = (key: 'about' | 'aboutBn', label: string) => <div className="wide"><Field label={label}><textarea lang={key === 'aboutBn' ? 'bn' : undefined} maxLength={2000} value={d[key] ?? ''} onChange={(e) => set({ [key]: e.target.value || null })} /></Field></div>;
  return (
    <fieldset disabled={!canEdit} className="plain">
      <Card title={t('eng.theSurvey')}>
        <div className="form">
          <Field label={t('nameEn')}><input maxLength={200} value={d.title} onChange={(e) => set({ title: e.target.value })} /></Field>
          <Field label={t('nameBn')}><input lang="bn" maxLength={200} value={d.titleBn ?? ''} onChange={(e) => set({ titleBn: e.target.value || null })} /></Field>
          <Field label={t('eng.kind')}><select value={d.kind} onChange={(e) => set({ kind: e.target.value as SurveyKind })}>{surveyKinds.map((k) => <option key={k} value={k}>{t(`eng.kind.${k}`)}</option>)}</select></Field>
          <Field label={t('eng.when')}>
            <select value={d.moment ?? ''} onChange={(e) => set(e.target.value ? { moment: e.target.value as SurveyMoment, momentDays: e.target.value === 'AfterJoining' ? 30 : 14, repeatMonths: d.repeatMonths ?? 6 } : { moment: null, momentDays: 0 })}>
              <option value="">{t('eng.when.all')}</option><option value="AfterJoining">{t('eng.when.AfterJoining')}</option><option value="BeforeLeaving">{t('eng.when.BeforeLeaving')}</option>
            </select>
          </Field>
          {d.moment && <Field label={t(`eng.days.${d.moment}`)}><input type="number" min={0} max={365} required value={d.momentDays ?? 0} onChange={(e) => set({ momentDays: Number(e.target.value) })} /></Field>}
          {d.moment && <p className="hint wide">{t('eng.momentNote')}</p>}
          <Field label={t('eng.firstDay')}><input type="date" value={d.from} onChange={(e) => set({ from: e.target.value })} /></Field>
          {!(d.moment && d.repeatMonths) && <Field label={t('lms.lastDay')}><input type="date" min={d.from} value={d.to} onChange={(e) => set({ to: e.target.value })} /></Field>}
          <Field label={t(d.moment ? 'eng.period' : 'eng.repeat')}><select value={d.repeatMonths ?? ''} onChange={(e) => set({ repeatMonths: e.target.value ? Number(e.target.value) : null })}><option value="">{t('eng.once')}</option>{[1, 2, 3, 4, 6, 12].map((m) => <option key={m} value={m}>{t('eng.everyMonths', { n: m })}</option>)}</select></Field>
          {area('about', t('lms.aboutEn'))}{area('aboutBn', t('lms.aboutBn'))}
          <div className="wide"><label className="check"><input type="checkbox" checked={d.isAnonymous} onChange={(e) => set({ isAnonymous: e.target.checked })} />{t('eng.isAnonymous')}</label><p className="hint">{t(d.isAnonymous ? 'eng.isAnonymousNote' : 'eng.isNamedNote')}</p></div>
        </div>
      </Card>
      <Card title={t('eng.whoIsAsked')}><AudienceForm value={d.audience} onChange={(audience: AudienceRule) => set({ audience })} setup={setup} /></Card>
      <Card title={t('eng.questions')} actions={canEdit && <><button type="button" disabled={starter.isPending} onClick={() => starter.mutate(undefined)}>{t('eng.starter')}</button>{setup.canDraft && <button type="button" onClick={() => setDrafting(true)}>{t('eng.draftQuestions')}</button>}</>}>
        <ErrorNote error={starter.error} />
        {d.questions.length === 0 && <p className="empty">{t('eng.noQuestions')}</p>}
        {d.questions.map((q, i) => (
          <div key={q.id} className="line">
            <div className="form four">
              <Field label={t('eng.answerKind')}><select value={q.kind} onChange={(e) => { const kind = e.target.value as AskKind; setQuestion(i, { kind, options: kind === 'Choice' || kind === 'Choices' ? q.options ?? [1, 2].map(() => ({ id: newId().slice(0, 13), text: '', textBn: null })) : null }); }}>{askKinds.map((k) => <option key={k} value={k}>{t(`eng.ask.${k}`)}</option>)}</select></Field>
              <Field label={t('eng.theme')}><select value={q.theme} onChange={(e) => setQuestion(i, { theme: e.target.value as Theme })}>{themes.map((x) => <option key={x} value={x}>{t(`eng.theme.${x}`)}</option>)}</select></Field>
              <label className="check"><input type="checkbox" checked={q.isRequired} onChange={(e) => setQuestion(i, { isRequired: e.target.checked })} />{t('eng.required')}</label>
              <div className="wide"><Field label={`${n(i + 1)}. ${t('eng.questionEn')}`}><input maxLength={500} value={q.text} onChange={(e) => setQuestion(i, { text: e.target.value })} /></Field></div>
              <div className="wide"><Field label={t('eng.questionBn')}><input lang="bn" maxLength={500} value={q.textBn ?? ''} onChange={(e) => setQuestion(i, { textBn: e.target.value || null })} /></Field></div>
              {q.options && (
                <div className="wide">
                  {q.options.map((o, x) => {
                    const setOption = (next: object) => setQuestion(i, { options: q.options!.map((y, z) => (z === x ? { ...y, ...next } : y)) });
                    return <div key={o.id} className="option"><input aria-label={`${t('eng.optionEn')} ${n(x + 1)}`} placeholder={t('eng.optionEn')} maxLength={200} value={o.text} onChange={(e) => setOption({ text: e.target.value })} /><input lang="bn" aria-label={`${t('eng.optionBn')} ${n(x + 1)}`} placeholder={t('eng.optionBn')} maxLength={200} value={o.textBn ?? ''} onChange={(e) => setOption({ textBn: e.target.value || null })} />{canEdit && q.options!.length > 2 && <button type="button" className="link" onClick={() => setQuestion(i, { options: q.options!.filter((y) => y.id !== o.id) })}>{t('remove')}</button>}</div>;
                  })}
                  {canEdit && q.options.length < 20 && <button type="button" className="link" onClick={() => setQuestion(i, { options: [...q.options!, { id: newId().slice(0, 13), text: '', textBn: null }] })}>{t('eng.addOption')}</button>}
                </div>
              )}
            </div>
            {canEdit && <div className="actions end">{i > 0 && <button type="button" className="link" onClick={() => move(i, -1)}>{t('eng.up')}</button>}{i < d.questions.length - 1 && <button type="button" className="link" onClick={() => move(i, 1)}>{t('eng.down')}</button>}<button type="button" className="link" onClick={() => set({ questions: d.questions.filter((x) => x.id !== q.id) })}>{t('remove')}</button></div>}
          </div>
        ))}
        {canEdit && <button type="button" onClick={() => set({ questions: [...d.questions, { id: newId().slice(0, 13), kind: 'Scale', text: '', textBn: null, theme: 'Work', isRequired: true, options: null }] })}>{t('eng.addQuestion')}</button>}
      </Card>
      {canEdit && (
        <div className="decision">
          <ErrorNote error={save.error ?? release.error ?? remove.error} />
          <span className="hint">{t('eng.releaseNote')}</span>
          <div className="actions end">
            {survey && <button type="button" className="danger" disabled={remove.isPending} onClick={() => remove.mutate(undefined)}>{t('remove')}</button>}
            <button type="button" disabled={!ready || save.isPending} onClick={() => save.mutate(undefined)}>{t('save')}</button>
            {survey?.state !== 'Planned' && <button type="button" className="primary" disabled={!ready || release.isPending} onClick={() => release.mutate(undefined)}>{t('eng.release')}</button>}
          </div>
        </div>
      )}
      {drafting && (
        <FormDialog title={t('eng.draftQuestions')} submit={t(draft.isPending ? 'thinking' : 'eng.draft')} onClose={() => setDrafting(false)} error={draft.error} busy={draft.isPending} onSubmit={(form) => draft.mutate(form)}>
          <div className="wide"><Field label={t('eng.draftAbout')}><textarea name="about" required maxLength={1000} /></Field><p className="hint">{t('eng.draftNote')}</p></div>
        </FormDialog>
      )}
    </fieldset>
  );
}

const tone = (average: number) => (average >= 4 ? 'fits' : average < 3 ? 'gap' : undefined);

export function SurveyResultsPage({ me }: { me: Me }) {
  const { id } = useParams();
  const { t, n, date } = useI18n();
  const isHr = me.roles.includes('HrAdmin') || me.roles.includes('HrHead');
  const [summary, setSummary] = useState<{ name: string; about: string; idea: string | null }[]>();
  const [acting, setActing] = useState<{ title?: string; text?: string; theme?: Theme }>();
  const results = useApi<SurveyResults>(`/engagement/surveys/${id}/results`);
  const share = useSend((isShared: boolean) => api.post(`/engagement/surveys/${id}/share`, { isShared }));
  const draft = useSend(() => api.post<{ themes: { name: string; about: string; idea: string | null }[] }>(`/engagement/surveys/${id}/draft-summary`, {}), (r) => setSummary(r.themes));
  const save = useSave(() => api.put(`/engagement/surveys/${id}/summary`, { themes: summary }), () => setSummary(undefined));
  const change = (i: number, next: object) => setSummary(summary!.map((x, y) => (y === i ? { ...x, ...next } : x)));
  return (
    <Loaded query={results}>{(r) => (
      <Page title={r.title} note={`${date(r.from)} – ${date(r.closedOn < r.to ? r.closedOn : r.to)}`} actions={<><Link to={r.isFull ? '/engagement-admin?tab=surveys' : '/engagement'}>{t('eng.toSurveys')}</Link>{r.isFull && <button onClick={() => download(`/engagement/surveys/${id}/results.xlsx`, 'survey.xlsx')}>{t('excel')}</button>}{isHr && <button disabled={share.isPending} onClick={() => share.mutate(!r.isShared)}>{t(r.isShared ? 'eng.unshare' : 'eng.share')}</button>}</>}>
        {r.isAnonymous && <p className="notice">{t('eng.hiddenNote', { n: r.minimumGroup })}</p>}
        <div className="kpis">
          <Card><span>{t('eng.tookPart')}</span><strong>{t('percent', { n: r.percent })}</strong><small>{t('eng.ofPeople', { n: r.answered, of: r.invited })}</small></Card>
          <Card><span>{t('eng.score')}</span><strong>{r.score === null ? '–' : t('percent', { n: r.score })}</strong><small>{t('eng.scoreNote')}</small></Card>
          {r.questions.filter((q) => q.kind === 'Recommend').slice(0, 1).map((q) => <Card key={q.id}><span>{t('eng.promoters')}</span><strong>{q.result.promoters === null ? '–' : signed(q.result.promoters, n)}</strong><small>{t('eng.promotersNote')}</small></Card>)}
        </div>
        {r.themes.length > 0 && <Card title={t('eng.byTheme')}><ul className="bars wide-names">{r.themes.map((x) => <li key={x.theme}><span>{t(`eng.theme.${x.theme}`)}</span><i style={{ inlineSize: `${((x.average - 1) / 4) * 100}%` }} /><b>{t('eng.of5', { n: n(x.average) })}</b></li>)}</ul></Card>}
        {r.trend && (
          <Card title={t('eng.trend')}>
            <div className="scroll"><table className="matrix"><thead><tr><th>{t('eng.heldOn')}</th><th className="num">{t('eng.answers')}</th><th className="num">{t('eng.score')}</th>{shownThemes(r.trend).map((x) => <th key={x} className="num">{t(`eng.theme.${x}`)}</th>)}</tr></thead>
              <tbody>{r.trend.map((x) => <tr key={x.id} aria-current={x.id === r.id || undefined}><th>{date(x.from)}</th><td className="num">{n(x.answers)}</td><td className="num">{x.score === null ? '–' : t('percent', { n: x.score })}</td>{shownThemes(r.trend!).map((y) => <ThemeCell key={y} value={x.themes[y]} />)}</tr>)}</tbody></table></div>
          </Card>
        )}
        {(r.summary || isHr) && (
          <Card title={t('eng.whatPeopleSay')} actions={isHr && !summary && <>{r.questions.some((q) => q.comments.length > 0) && <button disabled={draft.isPending} onClick={() => draft.mutate(undefined)}>{t(draft.isPending ? 'thinking' : 'eng.draftSummary')}</button>}<button onClick={() => setSummary(r.summary?.themes ?? [{ name: '', about: '', idea: null }])}>{t(r.summary ? 'edit' : 'eng.writeSummary')}</button></>}>
            <ErrorNote error={draft.error} />
            {summary ? (
              <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData()); }}>
                <p className="notice">{t('eng.checkSummary')}</p>
                {summary.map((x, i) => (
                  <div key={i} className="line"><div className="form">
                    <div className="wide"><Field label={t('eng.themeName')}><input required maxLength={100} value={x.name} onChange={(e) => change(i, { name: e.target.value })} /></Field></div>
                    <Field label={t('eng.whatPeopleSay')}><textarea required maxLength={1000} value={x.about} onChange={(e) => change(i, { about: e.target.value })} /></Field>
                    <Field label={t('eng.idea')}><textarea maxLength={1000} value={x.idea ?? ''} onChange={(e) => change(i, { idea: e.target.value || null })} /></Field>
                  </div><div className="actions end"><button type="button" className="link" onClick={() => setSummary(summary.filter((_, y) => y !== i))}>{t('remove')}</button></div></div>
                ))}
                <ErrorNote error={save.error} />
                <div className="actions end"><button type="button" onClick={() => setSummary([...summary, { name: '', about: '', idea: null }])}>{t('eng.addTheme')}</button><button type="button" onClick={() => setSummary(undefined)}>{t('cancel')}</button><button className="primary" disabled={save.isPending}>{t('save')}</button></div>
              </form>
            ) : r.summary ? (
              <ul className="feed">{r.summary.themes.map((x, i) => <li key={i}><b>{x.name}</b><p className="long">{x.about}</p>{x.idea && <p className="long"><small>{t('eng.idea')}: </small>{x.idea}</p>}{isHr && <div className="actions"><button className="link" onClick={() => setActing({ title: x.idea?.slice(0, 200) ?? x.name, text: x.about })}>{t('eng.makeAction')}</button></div>}</li>)}</ul>
            ) : <p className="empty">{t('eng.noSummary')}</p>}
          </Card>
        )}
        <Groups title={t('eng.byUnit')} list={r.units} />
        <Groups title={t('eng.byTenure')} list={r.tenures?.map((x) => ({ ...x, name: t(`eng.tenure.${x.name as 'OverFive'}`) }))} />
        <Card title={t('eng.questions')}>
          <ul className="feed">
            {r.questions.map((q) => (
              <li key={q.id}>
                <p><b>{q.text}</b></p>
                <small>{t(`eng.theme.${q.theme}`)} · {t('eng.answersN', { n: q.result.answers })}{q.result.average !== null && ` · ${t('eng.average')} ${n(q.result.average)}`}{q.result.favourable !== null && ` · ${t('eng.favourable', { n: q.result.favourable })}`}</small>
                {q.result.isHidden ? <p className="hint">{t('eng.tooFew')}</p> : q.result.counts && <Counts question={q} />}
                {q.comments.length > 0 && <details><summary>{t('eng.commentsN', { n: q.comments.length })}</summary><ul className="comments">{q.comments.map((c, i) => <li key={i} className="long">{c}</li>)}</ul></details>}
                {isHr && <div className="actions"><button className="link" onClick={() => setActing({ theme: q.theme })}>{t('eng.makeAction')}</button></div>}
              </li>
            ))}
          </ul>
        </Card>
        {r.participation && r.participation.length > 0 && (
          <Card title={t('eng.participation')}><ul className="bars wide-names">{r.participation.map((p) => <li key={p.name}><span>{p.name}</span><i style={{ inlineSize: `${(100 * p.answered) / p.invited}%` }} /><b>{t('eng.ofPeople', { n: p.answered, of: p.invited })}</b></li>)}</ul></Card>
        )}
        {acting && <ActionDialog source={{ kind: 'Survey', id: r.id, ...acting }} onClose={() => setActing(undefined)} />}
      </Page>
    )}</Loaded>
  );
}

const signed = (value: number, n: (x: number) => string) => (value > 0 ? `+${n(value)}` : n(value));
const shownThemes = (list: { themes: Partial<Record<Theme, number>> }[]) => themes.filter((x) => list.some((l) => l.themes[x] !== undefined));

function ThemeCell({ value }: { value?: number }) {
  const { n } = useI18n();
  return <td className={`num ${(value && tone(value)) ?? ''}`}>{value === undefined ? '–' : n(value)}</td>;
}

function Counts({ question: q }: { question: SurveyResults['questions'][number] }) {
  const { t, n } = useI18n();
  const name = (key: string) => q.options?.find((o) => o.id === key)?.text ?? (q.kind === 'YesNo' ? t(key === '1' ? 'yes' : 'no') : q.kind === 'Scale' ? t(`eng.scale.${key as '1'}`) : n(Number(key)));
  return <ul className="bars wide-names small">{Object.entries(q.result.counts!).map(([key, count]) => <li key={key}><span>{name(key)}</span><i style={{ inlineSize: `${(100 * count) / q.result.answers}%` }} /><b>{n(count)}</b></li>)}</ul>;
}

function Groups({ title, list }: { title: string; list?: GroupLine[] | null }) {
  const { t, n } = useI18n();
  if (!list) return null;
  const shown = shownThemes(list);
  return (
    <Card title={title}>
      {list.length === 0 ? <p className="empty">{t('eng.noGroup')}</p> : (
        <div className="scroll"><table className="matrix"><thead><tr><th /><th className="num">{t('eng.answers')}</th>{shown.map((x) => <th key={x} className="num">{t(`eng.theme.${x}`)}</th>)}</tr></thead>
          <tbody>{list.map((g) => <tr key={g.name}><th>{g.name}</th><td className="num">{n(g.answers)}</td>{shown.map((x) => <ThemeCell key={x} value={g.themes[x]} />)}</tr>)}</tbody></table></div>
      )}
      <p className="legend"><span><i className="fit-box" />{t('eng.goodFrom4')}</span><span><i className="gap-box" />{t('eng.weakBelow3')}</span></p>
    </Card>
  );
}
