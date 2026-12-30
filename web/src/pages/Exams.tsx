import { useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  api, download, useApi, type CourseDetail, type Difficulty, type ExamData, type ExamDetail, type ExamResults, type ExamRow, type ExamRules, type ExamSection, type ExamVersion, type MarkingRow, type Question, type QuestionData,
  type QuestionType, type TrainingSetup,
} from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, newId, Page, Pager, Tabs, today, useMessage, useSave, useSend } from '../ui';
import { AudienceForm, isSomebody, nobody } from './Audience';
import { Input, useOption } from './Exam';
import { useLength } from './Training';
import { VersionStatus } from './TrainingAdmin';

const tabs = ['list', 'questions', 'marking'] as const;
const types: QuestionType[] = ['SingleChoice', 'Checkboxes', 'Dropdown', 'TrueFalse', 'ShortAnswer', 'Paragraph', 'FillBlanks', 'Matching', 'ChoiceGrid', 'CheckboxGrid', 'Rating', 'FileUpload'];
const difficulties: Difficulty[] = ['Easy', 'Medium', 'Hard'];

export function Exams() {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const tab = tabs.find((x) => x === params.get('tab')) ?? 'list';
  const setup = useApi<TrainingSetup>('/training/setup');
  return (
    <Page title={t('exams')} note={t('examsNote')}>
      <Tabs names={tabs.map((x) => [x, t(`lms.examTab.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      <Loaded query={setup}>{(s) => (
        <>
          {tab === 'list' && <ExamList setup={s} />}
          {tab === 'questions' && <Questions setup={s} />}
          {tab === 'marking' && <Marking />}
        </>
      )}</Loaded>
    </Page>
  );
}

function ExamList({ setup }: { setup: TrainingSetup }) {
  const { t, n } = useI18n();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [adding, setAdding] = useState(params.has('new'));
  const list = useApi<ExamRow[]>('/exams/');
  return (
    <Card title={t('lms.examTab.list')} actions={<button className="primary" onClick={() => setAdding(true)}>{t('lms.newExam')}</button>}>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('lms.noExamYet')}</p> : (
        <div className="scroll"><table>
          <thead><tr><th>{t('lms.exam')}</th><th>{t('lms.course')}</th><th>{t('state')}</th><th className="num">{t('lms.attempts')}</th><th className="num">{t('lms.passed')}</th><th className="num">{t('lms.toMark')}</th></tr></thead>
          <tbody>{all.map((x) => (
            <tr key={x.id}><td><Link to={`/exams/${x.id}`}><b>{x.title}</b></Link><br /><small>{x.code}</small></td><td>{x.course ?? t('lms.standsAlone')}{x.isRequired && <><br /><small>{t('lms.requiredExam')}</small></>}</td>
              <td>{x.isRetired ? <span className="status">{t('Closed')}</span> : <>{x.version ? t('version', { n: x.version }) : t('lms.notPublished')}{x.hasDraft && <> <span className="status wait">{t('lms.nextVersion')}</span></>}</>}</td>
              <td className="num">{n(x.attempts)}</td><td className="num">{n(x.passed)}</td><td className="num">{x.toMark > 0 ? <Link to="/exams?tab=marking">{n(x.toMark)}</Link> : '–'}</td></tr>
          ))}</tbody>
        </table></div>
      )}</Loaded>
      {adding && <ExamDialog setup={setup} courseId={params.get('new')} onClose={() => { setAdding(false); setParams({}, { replace: true }); }} onSaved={(id) => navigate(`/exams/${id}`)} />}
    </Card>
  );
}

function ExamDialog({ setup, exam, courseId, onClose, onSaved }: { setup: TrainingSetup; exam?: ExamDetail; courseId?: string | null; onClose: () => void; onSaved?: (id: string) => void }) {
  const { t } = useI18n();
  const d: Partial<ExamData> = exam?.data ?? { courseId, isRequired: true };
  const [course, setCourse] = useState(d.courseId ?? '');
  const save = useSave((form) => {
    const data = { title: form.get('title'), titleBn: form.get('titleBn') || null, courseId: course || null, isRequired: form.has('isRequired'), isRetired: form.has('isRetired') };
    return exam ? api.put<{ id: string }>(`/exams/${exam.id}`, data) : api.post<{ id: string }>('/exams/', { code: form.get('code'), data });
  }, ({ id }) => { onClose(); onSaved?.(id); });
  return (
    <FormDialog title={t(exam ? 'lms.exam' : 'lms.newExam')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('code')}><input name="code" required maxLength={30} disabled={!!exam} defaultValue={exam?.code} /></Field>
      <Field label={t('lms.course')}><select value={course} onChange={(e) => setCourse(e.target.value)}><option value="">{t('lms.standsAlone')}</option>{setup.courses.filter((c) => !c.isRetired || c.id === course).map((c) => <option key={c.id} value={c.id}>{c.title}</option>)}</select></Field>
      <Field label={t('nameEn')}><input name="title" required maxLength={200} defaultValue={d.title} /></Field>
      <Field label={t('nameBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={d.titleBn ?? ''} /></Field>
      {course && <Check name="isRequired" on={d.isRequired}>{t('lms.requiredNote')}</Check>}
      {exam && <Check name="isRetired" on={d.isRetired}>{t('lms.retiredExam')}</Check>}
    </FormDialog>
  );
}

export function ExamAdminPage() {
  const { id } = useParams();
  const { t, time } = useI18n();
  const length = useLength();
  const navigate = useNavigate();
  const message = useMessage();
  const [editing, setEditing] = useState(false);
  const [opening, setOpening] = useState(false);
  const setup = useApi<TrainingSetup>('/training/setup');
  const exam = useApi<ExamDetail>(`/exams/${id}`);
  const next = useSend(() => api.post<{ id: string }>(`/exams/${id}/versions`, {}), (r) => navigate(`/exams/versions/${r.id}`));
  const cancel = useSend((s: string) => api.remove(`/exams/schedules/${s}`), () => message(t('saved')));
  return (
    <Loaded query={setup}>{(s) => <Loaded query={exam}>{(x) => (
      <Page title={x.title} note={`${x.code} · ${x.course ?? t('lms.standsAlone')}`} actions={<><Link to="/exams">{t('lms.back')}</Link><button onClick={() => setEditing(true)}>{t('edit')}</button></>}>
        <Card title={t('lms.paperTitle')} actions={(x.versions.length === 0 || x.versions[0].state === 'Published') && <button disabled={next.isPending} onClick={() => next.mutate(undefined)}>{t(x.versions.length ? 'lms.newVersion' : 'lms.writePaper')}</button>}>
          <ErrorNote error={next.error} />
          {x.versions.length === 0 && <p className="empty">{t('lms.noPaper')}</p>}
          <ul className="requests">{x.versions.map((v, i) => (
            <li key={v.id}><Link to={`/exams/versions/${v.id}`}>{t('version', { n: v.number })}</Link><span>{t('lms.questionsN', { n: v.questions })} · {length(v.rules.minutes)} · {t('lms.passFrom', { n: v.rules.passPercent })}</span><VersionStatus state={v.state} status={v.requestStatus} isInForce={x.versions.findIndex((y) => y.state === 'Published') === i} /></li>
          ))}</ul>
        </Card>
        <Card title={t('lms.schedules')} actions={x.versions.some((v) => v.state === 'Published') && !x.data.isRetired && <button className="primary" onClick={() => setOpening(true)}>{t('lms.openExam')}</button>}>
          <p className="hint">{t('lms.schedulesNote')}</p>
          <ErrorNote error={cancel.error} />
          <ul className="requests">{x.schedules.map((o) => {
            const state = o.isCancelled ? 'cancelled' : o.to && Date.parse(o.to) < Date.now() ? 'over' : Date.parse(o.from) > Date.now() ? 'planned' : 'open';
            const names = (ids: string[], list: { id: string; name: string }[]) => ids.map((i) => list.find((y) => y.id === i)?.name).filter(Boolean);
            const a = o.audience;
            return (
              <li key={o.id}><b>{time(o.from)} – {o.to ? time(o.to) : t('noEnd')}</b>
                <span>{!a ? t('lms.whoeverHasIt') : a.everyone ? t('lms.everyone') : [...names(a.unitIds, s.units), ...names(a.positionIds, s.positions), ...names(a.gradeIds, s.grades), ...names(a.locationIds, s.locations), a.employmentIds.length > 0 && t('lms.namedN', { n: a.employmentIds.length })].filter(Boolean).join(', ')} · {o.byName}</span>
                <span className={`status ${state === 'open' ? 'good' : state === 'planned' ? 'wait' : ''}`}>{t(`lms.schedule.${state}`)}</span>{(state === 'open' || state === 'planned') && <button className="link" disabled={cancel.isPending} onClick={() => cancel.mutate(o.id)}>{t('lms.closeExam')}</button>}</li>
            );
          })}</ul>
        </Card>
        <Results id={x.id} />
        {editing && <ExamDialog setup={s} exam={x} onClose={() => setEditing(false)} />}
        {opening && <ScheduleDialog setup={s} exam={x} onClose={() => setOpening(false)} />}
      </Page>
    )}</Loaded>}</Loaded>
  );
}

function ScheduleDialog({ setup, exam, onClose }: { setup: TrainingSetup; exam: ExamDetail; onClose: () => void }) {
  const { t } = useI18n();
  const [who, setWho] = useState(nobody);
  const [all, setAll] = useState(exam.data.courseId !== null);
  const save = useSave((form) => api.post('/exams/schedules', { examId: exam.id, from: form.get('from'), to: form.get('to') || null, audience: all ? null : who }), onClose);
  return (
    <FormDialog title={t('lms.openExam')} submit={t('lms.openExam')} onClose={onClose} error={save.error} busy={save.isPending || (!all && !isSomebody(who))} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('from')}><input name="from" type="datetime-local" required defaultValue={`${today()}T00:00`} /></Field>
      <Field label={t('lms.toOptional')}><input name="to" type="datetime-local" /></Field>
      <p className="wide hint">{t('lms.companyTime')}</p>
      {exam.data.courseId && <label className="check wide"><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />{t('lms.whoeverHasItNote')}</label>}
      {!all && <AudienceForm value={who} onChange={setWho} setup={setup} />}
    </FormDialog>
  );
}

function Results({ id }: { id: string }) {
  const { t, n, time } = useI18n();
  const [page, setPage] = useState(1);
  const results = useApi<ExamResults>(`/exams/${id}/results?page=${page}`);
  return (
    <Card title={t('lms.results')} actions={!!results.data?.total && <button onClick={() => download(`/exams/${id}/results.xlsx`, 'exam-results.xlsx')}>{t('excel')}</button>}>
      <Loaded query={results}>{(r) => r.total === 0 ? <p className="empty">{t('lms.noResults')}</p> : (
        <>
          <div className="scroll"><table>
            <thead><tr><th>{t('employee')}</th><th className="num">{t('lms.attempt')}</th><th>{t('lms.handedInAt')}</th><th className="num">{t('lms.percent')}</th><th>{t('lms.result')}</th><th className="num">{t('lms.timesAway')}</th></tr></thead>
            <tbody>{r.items.map((a) => (
              <tr key={a.id}><td>{a.state === 'Running' ? a.employee : <Link to={`/training/results/${a.id}`}>{a.employee}</Link>}</td><td className="num">{n(a.number)}</td><td>{a.handedInAt ? time(a.handedInAt) : '–'}</td><td className="num">{a.percent === null ? '–' : n(a.percent)}</td>
                <td>{a.isPassed === null ? <span className="status wait">{t(a.state === 'Running' ? 'lms.running' : 'lms.toMark')}</span> : <span className={`status ${a.isPassed ? 'good' : 'bad'}`}>{t(a.isPassed ? 'lms.passed' : 'lms.notPassed')}</span>}</td><td className="num">{n(a.timesAway ?? 0)}</td></tr>
            ))}</tbody>
          </table></div>
          <Pager total={r.total} size={r.pageSize} page={page} onChange={setPage} />
          {r.questions.length > 0 && <><h3>{t('lms.hardest')}</h3><p className="hint">{t('lms.hardestNote')}</p><ul className="requests">{r.questions.map((q) => <li key={q.id}><b className="grow">{q.text}</b><span className="progress"><i><i style={{ inlineSize: `${q.percent}%` }} /></i>{t('percent', { n: q.percent })}</span></li>)}</ul></>}
        </>
      )}</Loaded>
    </Card>
  );
}

function Marking() {
  const { t, time } = useI18n();
  const list = useApi<MarkingRow[]>('/exams/marking');
  return (
    <Card title={t('lms.examTab.marking')}>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('lms.nothingToMark')}</p> : (
        <ul className="requests">{all.map((a) => <li key={a.id}>{a.isMine ? <b>{a.exam}</b> : <Link to={`/training/results/${a.id}`}>{a.employee}: {a.exam}</Link>}<span>{time(a.handedInAt)}</span><span className="status wait">{a.isMine ? t('lms.notYourOwn') : t('lms.answersN', { n: a.open })}</span></li>)}</ul>
      )}</Loaded>
    </Card>
  );
}

const empty = (type: QuestionType): QuestionData => ({
  type, text: '', options: type === 'TrueFalse' ? ['True', 'False'] : type === 'Rating' ? ['1', '2', '3', '4', '5'] : ['', ''], rows: ['Matching', 'ChoiceGrid', 'CheckboxGrid', 'FillBlanks'].includes(type) ? ['', ''] : [],
  right: ['ChoiceGrid', 'CheckboxGrid', 'Matching'].includes(type) ? [[], []] : [[]], words: type === 'FillBlanks' ? [[], []] : type === 'ShortAnswer' ? [[]] : [], marks: 1, partMarks: false, explanation: null, guide: null, difficulty: 'Medium', tags: [], isRetired: false,
});

function Questions({ setup }: { setup: TrainingSetup }) {
  const { t, n } = useI18n();
  const [params, setParams] = useSearchParams();
  const bank = setup.banks.find((b) => b.id === params.get('bank')) ?? setup.banks[0];
  const [editing, setEditing] = useState<{ id?: string; data?: QuestionData }>();
  const [naming, setNaming] = useState<'new' | 'edit'>();
  const [drafting, setDrafting] = useState(false);
  const [search, setSearch] = useState('');
  const list = useApi<Question[]>(`/exams/questions?all=true&bankId=${bank?.id}`, !!bank);
  const choose = (id: string) => setParams({ tab: 'questions', bank: id }, { replace: true });
  const saveBank = useSave((form) => (naming === 'edit' ? api.put<{ id: string }>(`/exams/banks/${bank.id}`, Object.fromEntries(form)) : api.post<{ id: string }>('/exams/banks', Object.fromEntries(form))), ({ id }) => { setNaming(undefined); choose(id); });
  return (
    <Card title={t('lms.examTab.questions')} actions={<><button onClick={() => setNaming('new')}>{t('lms.newBank')}</button>{bank && setup.canDraft && <button onClick={() => setDrafting(true)}>{t('lms.draftQuestions')}</button>}{bank && <button className="primary" onClick={() => setEditing({})}>{t('lms.newQuestion')}</button>}</>}>
      {!bank ? <p className="empty">{t('lms.noBank')}</p> : (
        <>
          <div className="filters">
            <Field label={t('lms.bank')}><select value={bank.id} onChange={(e) => choose(e.target.value)}>{setup.banks.map((b) => <option key={b.id} value={b.id}>{b.name} ({n(b.questions)})</option>)}</select></Field>
            <Field label={t('lms.searchQuestion')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
            <button className="link" onClick={() => setNaming('edit')}>{t('lms.renameBank')}</button>
          </div>
          {bank.about && <p className="hint">{bank.about}</p>}
          <Loaded query={list}>{(all) => {
            const shown = all.filter((q) => fits(q, search));
            return shown.length === 0 ? <p className="empty">{t('lms.noQuestions')}</p> : (
              <ul className="requests">{shown.map((q) => (
                <li key={q.id}><b className="grow">{q.data.text}</b><span><Kind q={q.data} />{q.data.tags.length > 0 && ` · ${q.data.tags.join(', ')}`}</span>{q.data.isRetired && <span className="status">{t('Closed')}</span>}<button className="link last" onClick={() => setEditing(q)}>{t('edit')}</button></li>
              ))}</ul>
            );
          }}</Loaded>
        </>
      )}
      {naming && (
        <FormDialog title={t(naming === 'new' ? 'lms.newBank' : 'lms.bank')} submit={t('save')} onClose={() => setNaming(undefined)} error={saveBank.error} busy={saveBank.isPending} onSubmit={(form) => saveBank.mutate(form)}>
          <Field label={t('name')}><input name="name" required maxLength={200} defaultValue={naming === 'edit' ? bank.name : ''} /></Field><Field label={t('lms.about')}><input name="about" maxLength={200} defaultValue={(naming === 'edit' && bank.about) || ''} /></Field>
        </FormDialog>
      )}
      {editing && <QuestionDialog bankId={bank.id} id={editing.id} data={editing.data} onClose={() => setEditing(undefined)} />}
      {drafting && <DraftDialog setup={setup} bankId={bank.id} onClose={() => setDrafting(false)} />}
    </Card>
  );
}

const fits = (q: Question, search: string) => `${q.data.text} ${q.data.tags.join(' ')}`.toLowerCase().includes(search.trim().toLowerCase());

function Kind({ q }: { q: QuestionData }) {
  const { t } = useI18n();
  return <>{t(`lms.type.${q.type}`)} · {t(`lms.difficulty.${q.difficulty}`)} · {t('lms.marksN', { n: q.marks })}</>;
}

/** One form for the twelve kinds. What a kind does not need is not shown. */
function QuestionDialog({ bankId, id, data, onClose }: { bankId: string; id?: string; data?: QuestionData; onClose: () => void }) {
  const { t } = useI18n();
  const [q, setQ] = useState<QuestionData>(data ?? empty('SingleChoice'));
  const [trying, setTrying] = useState(false);
  const set = (part: Partial<QuestionData>) => setQ({ ...q, ...part });
  const save = useSave(() => api[id ? 'put' : 'post'](id ? `/exams/questions/${id}` : '/exams/questions', { bankId, data: cleaned(q) }), onClose);
  const one = ['SingleChoice', 'Dropdown', 'TrueFalse', 'ChoiceGrid'].includes(q.type);
  const isGrid = q.type === 'ChoiceGrid' || q.type === 'CheckboxGrid';
  const mark = (row: number, place: number) => set({ right: q.right.map((r, i) => (i !== row ? r : one ? [place] : r.includes(place) ? r.filter((x) => x !== place) : [...r, place])) });
  const dropOption = (place: number) => set({ options: q.options.filter((_, i) => i !== place), right: q.right.map((r) => r.filter((x) => x !== place).map((x) => (x > place ? x - 1 : x))) });
  const dropRow = (row: number) => set({ rows: q.rows.filter((_, i) => i !== row), right: q.right.filter((_, i) => i !== row), words: q.words.filter((_, i) => i !== row) });
  const setOption = (place: number, value: string) => set({ options: q.options.map((o, i) => (i === place ? value : o)) });
  const setRow = (row: number, value: string) => set({ rows: q.rows.map((r, i) => (i === row ? value : r)) });
  const setWords = (row: number, value: string) => set({ words: q.words.map((w, i) => (i === row ? value.split(';') : w)) });
  const mayBePart = ['Checkboxes', 'ChoiceGrid', 'CheckboxGrid', 'Matching', 'FillBlanks'].includes(q.type);
  const byPerson = q.type === 'Paragraph' || q.type === 'FileUpload' || (q.type === 'ShortAnswer' && !q.words[0]?.some((w) => w.trim()));
  return (
    <FormDialog title={t(id ? 'lms.question' : 'lms.newQuestion')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('lms.kindOfQuestion')}><select value={q.type} onChange={(e) => { const next = empty(e.target.value as QuestionType); setQ({ ...next, text: q.text, marks: q.marks, explanation: q.explanation, difficulty: q.difficulty, tags: q.tags, options: next.type !== 'TrueFalse' && next.type !== 'Rating' && !['TrueFalse', 'Rating'].includes(q.type) ? q.options : next.options }); }}>{types.map((x) => <option key={x} value={x}>{t(`lms.type.${x}`)}</option>)}</select></Field>
      <Field label={t('lms.marks')}><input type="number" min={0} max={100} step={0.25} required value={q.marks} onChange={(e) => set({ marks: Number(e.target.value) })} /></Field>
      <div className="wide"><Field label={t('lms.questionText')}><textarea required maxLength={4000} value={q.text} onChange={(e) => set({ text: e.target.value })} /></Field></div>
      {q.type === 'TrueFalse' && <Field label={t('lms.rightAnswer')}><select required value={q.right[0]?.[0] ?? ''} onChange={(e) => set({ right: [[Number(e.target.value)]] })}><option value="" disabled>{t('choose')}</option><option value={0}>{t('lms.true')}</option><option value={1}>{t('lms.false')}</option></select></Field>}
      {(['SingleChoice', 'Dropdown', 'Checkboxes', 'Rating'].includes(q.type) || isGrid) && (
        <div className="wide">
          <span className="hint">{t(q.type === 'Rating' ? 'lms.scaleNote' : isGrid ? 'lms.columnsNote' : one ? 'lms.oneRightNote' : 'lms.severalRightNote')}</span>
          {q.options.map((o, i) => (
            <div key={i} className="option">{!isGrid && q.type !== 'Rating' && <input type={one ? 'radio' : 'checkbox'} name="right" aria-label={`${t('lms.rightAnswer')} ${i + 1}`} checked={!!q.right[0]?.includes(i)} onChange={() => mark(0, i)} />}
              <input aria-label={`${t('lms.option')} ${i + 1}`} required maxLength={500} value={o} onChange={(e) => setOption(i, e.target.value)} />{q.options.length > 2 && <button type="button" className="link" onClick={() => dropOption(i)}>{t('remove')}</button>}</div>
          ))}
          {q.options.length < 20 && <button type="button" className="link" onClick={() => set({ options: [...q.options, ''] })}>{t('lms.addOption')}</button>}
        </div>
      )}
      {isGrid && (
        <div className="wide">
          <span className="hint">{t('lms.rowsNote')}</span>
          <div className="scroll"><table className="grid"><thead><tr><td />{q.options.map((o, i) => <th key={i}>{o || i + 1}</th>)}<td /></tr></thead>
            <tbody>{q.rows.map((r, row) => <tr key={row}><td><input aria-label={`${t('lms.row')} ${row + 1}`} required maxLength={500} value={r} onChange={(e) => setRow(row, e.target.value)} /></td>{q.options.map((o, i) => <td key={i}><input type={one ? 'radio' : 'checkbox'} name={`right-${row}`} aria-label={`${r}: ${o}`} checked={!!q.right[row]?.includes(i)} onChange={() => mark(row, i)} /></td>)}<td>{q.rows.length > 1 && <button type="button" className="link" onClick={() => dropRow(row)}>{t('remove')}</button>}</td></tr>)}</tbody></table></div>
          <button type="button" className="link" onClick={() => set({ rows: [...q.rows, ''], right: [...q.right, []] })}>{t('lms.addRow')}</button>
        </div>
      )}
      {q.type === 'Matching' && (
        <div className="wide">
          <span className="hint">{t('lms.pairsNote')}</span>
          {q.options.map((o, i) => (
            <div key={i} className="option pair">{i < q.rows.length ? <input aria-label={`${t('lms.left')} ${i + 1}`} required maxLength={500} value={q.rows[i]} onChange={(e) => setRow(i, e.target.value)} /> : <span className="hint">{t('lms.extra')}</span>}<input aria-label={`${t('lms.right')} ${i + 1}`} required maxLength={500} value={o} onChange={(e) => setOption(i, e.target.value)} />
              {(i >= q.rows.length || q.rows.length > 2) && <button type="button" className="link" onClick={() => set({ options: q.options.filter((_, k) => k !== i), rows: q.rows.filter((_, k) => k !== i) })}>{t('remove')}</button>}</div>
          ))}
          <div className="actions"><button type="button" className="link" onClick={() => set({ rows: [...q.rows, ''], options: [...q.options.slice(0, q.rows.length), '', ...q.options.slice(q.rows.length)] })}>{t('lms.addPair')}</button><button type="button" className="link" onClick={() => set({ options: [...q.options, ''] })}>{t('lms.addExtra')}</button></div>
        </div>
      )}
      {q.type === 'FillBlanks' && (
        <div className="wide">
          <span className="hint">{t('lms.blanksNote')}</span>
          {q.rows.map((r, i) => <div key={i} className="option pair"><input aria-label={`${t('lms.blank')} ${i + 1}`} placeholder={t('lms.blank')} required maxLength={500} value={r} onChange={(e) => setRow(i, e.target.value)} /><input aria-label={`${t('lms.accepted')} ${i + 1}`} placeholder={t('lms.accepted')} required value={q.words[i].join(';')} onChange={(e) => setWords(i, e.target.value)} />{q.rows.length > 1 && <button type="button" className="link" onClick={() => dropRow(i)}>{t('remove')}</button>}</div>)}
          <button type="button" className="link" onClick={() => set({ rows: [...q.rows, ''], words: [...q.words, []] })}>{t('lms.addBlank')}</button>
        </div>
      )}
      {q.type === 'ShortAnswer' && <div className="wide"><Field label={t('lms.accepted')}><input value={(q.words[0] ?? []).join(';')} onChange={(e) => set({ words: [e.target.value.split(';')] })} /></Field><p className="hint">{t('lms.acceptedNote')}</p></div>}
      {byPerson && <div className="wide"><Field label={t('lms.guideNote')}><textarea maxLength={2000} value={q.guide ?? ''} onChange={(e) => set({ guide: e.target.value || null })} /></Field></div>}
      <div className="wide"><Field label={t('lms.explanationNote')}><input maxLength={2000} value={q.explanation ?? ''} onChange={(e) => set({ explanation: e.target.value || null })} /></Field></div>
      <Field label={t('lms.difficulty')}><select value={q.difficulty} onChange={(e) => set({ difficulty: e.target.value as Difficulty })}>{difficulties.map((x) => <option key={x} value={x}>{t(`lms.difficulty.${x}`)}</option>)}</select></Field>
      <Field label={t('lms.tags')}><input defaultValue={q.tags.join(', ')} onChange={(e) => set({ tags: e.target.value.split(',').map((x) => x.trim()).filter(Boolean) })} /></Field>
      {mayBePart && <label className="check"><input type="checkbox" checked={q.partMarks} onChange={(e) => set({ partMarks: e.target.checked })} />{t('lms.partMarks')}</label>}
      {id && <label className="check"><input type="checkbox" checked={q.isRetired} onChange={(e) => set({ isRetired: e.target.checked })} />{t('lms.retiredQuestion')}</label>}
      <div className="wide"><button type="button" className="link" onClick={() => setTrying(!trying)}>{t(trying ? 'lms.hidePreview' : 'lms.preview')}</button>{trying && <Preview q={cleaned(q)} />}</div>
    </FormDialog>
  );
}

/** In a pair the right side stands beside the left one, so the key follows from the places. */
const cleaned = (q: QuestionData): QuestionData => ({ ...q, right: q.type === 'Matching' ? q.rows.map((_, i) => [i]) : q.right, words: q.words.map((w) => w.map((x) => x.trim()).filter(Boolean)) });

function Preview({ q }: { q: QuestionData }) {
  const [answer, setAnswer] = useState<Parameters<typeof Input>[0]['answer']>({ of: 'preview' });
  return <fieldset key={q.type} className="line question-card"><legend className="long">{q.text}</legend><Input q={{ ...q, id: 'preview' }} answer={answer} onChange={setAnswer} /></fieldset>;
}

function DraftDialog({ setup, bankId, onClose }: { setup: TrainingSetup; bankId: string; onClose: () => void }) {
  const { t, n } = useI18n();
  const message = useMessage();
  const option = useOption();
  const [course, setCourse] = useState('');
  const [drafts, setDrafts] = useState<QuestionData[]>();
  const [chosen, setChosen] = useState<number[]>([]);
  const detail = useApi<CourseDetail>(`/training/courses/${course}`, !!course);
  const version = detail.data?.versions.find((v) => v.items > 0);
  const ask = useSend((form: FormData) => api.post<QuestionData[]>('/exams/questions/draft', { versionId: version!.id, count: Number(form.get('count')), type: form.get('type'), difficulty: form.get('difficulty') }), (list) => { setDrafts(list); setChosen(list.map((_, i) => i)); });
  const save = useSend(async () => { for (const i of chosen) await api.post('/exams/questions', { bankId, data: drafts![i] }); }, () => { message(t('lms.questionsSaved', { n: chosen.length })); onClose(); });
  return (
    <FormDialog title={t('lms.draftQuestions')} submit={t(drafts?.length ? 'lms.saveChosen' : ask.isPending ? 'thinking' : 'lms.makeDrafts')} onClose={onClose} error={ask.error ?? save.error} busy={ask.isPending || save.isPending || !version || (!!drafts?.length && chosen.length === 0)}
      onSubmit={(form) => (drafts?.length ? save.mutate(undefined) : ask.mutate(form))}>
      <p className="wide hint">{t('lms.draftNote')}</p>
      <Field label={t('lms.course')}><select required value={course} disabled={!!drafts?.length} onChange={(e) => setCourse(e.target.value)}><option value="">{t('choose')}</option>{setup.courses.map((c) => <option key={c.id} value={c.id}>{c.title}</option>)}</select>{detail.data && !version && <small>{t('lms.noContent')}</small>}</Field>
      <Field label={t('lms.kindOfQuestion')}><select name="type" disabled={!!drafts?.length}>{(['SingleChoice', 'Checkboxes', 'TrueFalse', 'Paragraph'] as const).map((x) => <option key={x} value={x}>{t(`lms.type.${x}`)}</option>)}</select></Field>
      <Field label={t('lms.difficulty')}><select name="difficulty" defaultValue="Medium" disabled={!!drafts?.length}>{difficulties.map((x) => <option key={x} value={x}>{t(`lms.difficulty.${x}`)}</option>)}</select></Field>
      <Field label={t('lms.howMany')}><input name="count" type="number" min={1} max={20} required defaultValue={5} disabled={!!drafts?.length} /></Field>
      {drafts?.length === 0 && <p className="wide notice">{t('lms.noDrafts')}</p>}
      {!!drafts?.length && (
        <ul className="wide drafts">{drafts.map((q, i) => (
          <li key={i}><label className="check"><input type="checkbox" checked={chosen.includes(i)} onChange={() => setChosen(chosen.includes(i) ? chosen.filter((x) => x !== i) : [...chosen, i])} /><b>{n(i + 1)}. {q.text}</b></label>
            <ul className="given-options">{q.options.map((o, k) => <li key={k} className={q.right[0]?.includes(k) ? 'right' : undefined}>{option(q.type, o)}</li>)}</ul>{(q.explanation ?? q.guide) && <small>{q.explanation ?? q.guide}</small>}</li>
        ))}</ul>
      )}
    </FormDialog>
  );
}

export function ExamVersionPage() {
  const { id } = useParams();
  const version = useApi<ExamVersion>(`/exams/versions/${id}`);
  return <Loaded query={version}>{(v) => <PaperEditor key={v.id + v.state + v.requestStatus} version={v} />}</Loaded>;
}

/** The rules and the parts of an exam. The questions come from the banks and are frozen when it is sent. */
function PaperEditor({ version: v }: { version: ExamVersion }) {
  const { t, n } = useI18n();
  const length = useLength();
  const option = useOption();
  const message = useMessage();
  const navigate = useNavigate();
  const [rules, setRules] = useState(v.rules);
  const [sections, setSections] = useState<ExamSection[]>(v.sections.length > 0 ? v.sections : [{ id: newId(), title: t('lms.partN', { n: 1 }), about: null, questionIds: [], take: null }]);
  const [known, setKnown] = useState(() => new Map(v.questions.map((q) => [q.id, q.data])));
  const [choosing, setChoosing] = useState<string>();
  const set = (id: string, part: Partial<ExamSection>) => setSections(sections.map((s) => (s.id === id ? { ...s, ...part } : s)));
  const rule = (part: Partial<ExamRules>) => setRules({ ...rules, ...part });
  const body = () => ({ rules: { ...rules, instructions: rules.instructions || null }, sections });
  const save = useSend(() => api.put(`/exams/versions/${v.id}`, body()), () => message(t('saved')));
  const send = useSend(() => api.post(`/exams/versions/${v.id}/submit`, body()), () => { message(t('lms.sent')); navigate(`/exams/${v.examId}`); });
  const drop = useSend(() => api.remove(`/exams/versions/${v.id}`), () => navigate(`/exams/${v.examId}`));
  const asked = sections.reduce((sum, s) => sum + (s.take ?? s.questionIds.length), 0);
  const most = sections.reduce((sum, s) => sum + s.questionIds.map((q) => known.get(q)?.marks ?? 0).sort((a, b) => b - a).slice(0, s.take ?? undefined).reduce((a, b) => a + b, 0), 0);
  const numberField = (key: 'minutes' | 'passPercent' | 'attempts' | 'wrongPercent' | 'waitHours', min: number, max: number) => <Field key={key} label={t(`lms.rules.${key}`)}><input type="number" required min={min} max={max} value={rules[key]} onChange={(e) => rule({ [key]: Number(e.target.value) })} /></Field>;
  const busy = save.isPending || send.isPending || drop.isPending;
  return (
    <Page title={`${v.title}: ${t('version', { n: v.number })}`} note={<><VersionStatus state={v.state} status={v.requestStatus} isInForce={v.state === 'Published'} /> {t('lms.questionsN', { n: asked })} · {t('lms.marksN', { n: most })}</>}
      actions={<>{v.requestId && <Link to={`/approvals/${v.requestId}`}>{t('lms.toRequest')}</Link>}{v.canEdit && <Link to={`/exams/${v.examId}`}>{t('lms.back')}</Link>}</>}>
      <Card title={t('lms.rulesTitle')}>
        {v.canEdit ? (
          <div className="form">
            {numberField('minutes', 1, 600)}{numberField('passPercent', 1, 100)}{numberField('attempts', 1, 20)}{numberField('waitHours', 0, 720)}{numberField('wrongPercent', 0, 100)}
            <Field label={t('lms.rules.showRight')}><select value={rules.showRight} onChange={(e) => rule({ showRight: e.target.value as ExamRules['showRight'] })}>{(['Never', 'AfterPassing', 'Always'] as const).map((x) => <option key={x} value={x}>{t(`lms.show.${x}`)}</option>)}</select></Field>
            <div className="wide columns-2">{(['shuffleQuestions', 'shuffleOptions', 'learnAgain'] as const).map((key) => <label key={key} className="check"><input type="checkbox" checked={rules[key]} onChange={(e) => rule({ [key]: e.target.checked })} />{t(`lms.rules.${key}`)}</label>)}</div>
            <div className="wide"><Field label={t('lms.rules.instructions')}><textarea maxLength={4000} value={rules.instructions ?? ''} onChange={(e) => rule({ instructions: e.target.value })} /></Field></div>
          </div>
        ) : (
          <><Facts items={[[t('lms.rules.minutes'), length(rules.minutes)], ...(['passPercent', 'attempts', 'waitHours', 'wrongPercent'] as const).map((key) => [t(`lms.rules.${key}`), n(rules[key])] as [string, string]), [t('lms.rules.showRight'), t(`lms.show.${rules.showRight}`)], ...(['shuffleQuestions', 'shuffleOptions', 'learnAgain'] as const).map((key) => [t(`lms.rules.${key}`), t(rules[key] ? 'yes' : 'no')] as [string, string])]} />{rules.instructions && <p className="long notice">{rules.instructions}</p>}</>
        )}
      </Card>
      {sections.map((s) => (
        <Card key={s.id}>
          {v.canEdit ? (
            <div className="form bar-above">
              <Field label={t('lms.part')}><input maxLength={200} value={s.title} onChange={(e) => set(s.id, { title: e.target.value })} /></Field>
              <Field label={t('lms.about')}><input maxLength={1000} value={s.about ?? ''} onChange={(e) => set(s.id, { about: e.target.value || null })} /></Field>
              <Field label={t('lms.take', { n: s.questionIds.length })}><input type="number" min={1} max={s.questionIds.length} placeholder={t('all')} value={s.take ?? ''} onChange={(e) => set(s.id, { take: e.target.value ? Number(e.target.value) : null })} /></Field>
            </div>
          ) : <div className="card-head"><h2>{s.title}</h2><span>{s.take && t('lms.drawn', { take: s.take, n: s.questionIds.length })}</span></div>}
          {s.questionIds.length === 0 && <p className="hint">{t('lms.noQuestions')}</p>}
          <ol className="requests">{s.questionIds.map((id, i) => {
            const q = known.get(id);
            return q && (
              <li key={id}><details className="grow"><summary><b>{n(i + 1)}. {q.text}</b> <small><Kind q={q} /></small></summary><Key q={q} option={option} /></details>
                {v.canEdit && <span className="actions last">{i > 0 && <button className="link" onClick={() => set(s.id, { questionIds: s.questionIds.map((x, k) => (k === i - 1 ? id : k === i ? s.questionIds[i - 1] : x)) })}>{t('lms.up')}</button>}<button className="link" onClick={() => set(s.id, { questionIds: s.questionIds.filter((x) => x !== id), take: s.take && Math.min(s.take, s.questionIds.length - 1) || null })}>{t('remove')}</button></span>}</li>
            );
          })}</ol>
          {v.canEdit && <div className="actions end"><button onClick={() => setChoosing(s.id)}>{t('lms.chooseQuestions')}</button>{sections.length > 1 && <button className="link" onClick={() => setSections(sections.filter((x) => x !== s))}>{t('lms.dropPart')}</button>}</div>}
        </Card>
      ))}
      {v.canEdit && (
        <>
          <p className="bar-above"><button onClick={() => setSections([...sections, { id: newId(), title: t('lms.partN', { n: sections.length + 1 }), about: null, questionIds: [], take: null }])}>{t('lms.addPart')}</button></p>
          <div className="decision"><ErrorNote error={save.error ?? send.error ?? drop.error} /><p className="hint">{t('lms.freezeNote')}</p><div className="actions end"><button className="danger" disabled={busy} onClick={() => drop.mutate(undefined)}>{t('lms.dropVersion')}</button><button disabled={busy} onClick={() => save.mutate(undefined)}>{t('saveDraft')}</button><button className="primary" disabled={busy} onClick={() => send.mutate(undefined)}>{t('sendForApproval')}</button></div></div>
        </>
      )}
      {choosing && <ChooseDialog taken={sections.flatMap((s) => s.questionIds)} onClose={() => setChoosing(undefined)} onChoose={(list) => { setKnown(new Map([...known, ...list.map((q) => [q.id, q.data] as const)])); const s = sections.find((x) => x.id === choosing)!; set(s.id, { questionIds: [...s.questionIds, ...list.map((q) => q.id)] }); setChoosing(undefined); }} />}
    </Page>
  );
}

/** The question with its key, for whoever writes or approves the exam. */
function Key({ q, option }: { q: QuestionData; option: (type: QuestionType, text: string) => string }) {
  const { t } = useI18n();
  return (
    <>
      {q.rows.length === 0 && q.options.length > 0 && <ul className="given-options">{q.options.map((o, i) => <li key={i} className={q.right[0]?.includes(i) ? 'right' : undefined}>{option(q.type, o)}</li>)}</ul>}
      {q.rows.length > 0 && <ul className="given-options">{q.rows.map((r, i) => <li key={i}>{r}: <b>{q.options.length > 0 ? q.right[i]?.map((x) => q.options[x]).join(', ') : q.words[i]?.join(' / ')}</b></li>)}</ul>}
      {q.type === 'ShortAnswer' && !!q.words[0]?.length && <p>{t('lms.accepted')}: <b>{q.words[0].join(' / ')}</b></p>}
      {q.guide && <p className="hint long">{t('lms.guide')}: {q.guide}</p>}{q.explanation && <p className="hint long">{q.explanation}</p>}
    </>
  );
}

function ChooseDialog({ taken, onChoose, onClose }: { taken: string[]; onChoose: (list: Question[]) => void; onClose: () => void }) {
  const { t } = useI18n();
  const setup = useApi<TrainingSetup>('/training/setup');
  const [bank, setBank] = useState('');
  const [difficulty, setDifficulty] = useState('');
  const [search, setSearch] = useState('');
  const [chosen, setChosen] = useState<string[]>([]);
  const list = useApi<Question[]>(`/exams/questions${bank && `?bankId=${bank}`}`);
  const shown = (list.data ?? []).filter((q) => !taken.includes(q.id) && (!difficulty || q.data.difficulty === difficulty) && fits(q, search));
  const all = shown.length > 0 && shown.every((q) => chosen.includes(q.id));
  return (
    <FormDialog title={t('lms.chooseQuestions')} submit={t('lms.addN', { n: chosen.length })} onClose={onClose} error={list.error} busy={chosen.length === 0} onSubmit={() => onChoose(list.data!.filter((q) => chosen.includes(q.id)))}>
      <Field label={t('lms.bank')}><select value={bank} onChange={(e) => { setBank(e.target.value); setChosen([]); }}><option value="">{t('all')}</option>{setup.data?.banks.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
      <Field label={t('lms.difficulty')}><select value={difficulty} onChange={(e) => setDifficulty(e.target.value)}><option value="">{t('all')}</option>{difficulties.map((x) => <option key={x} value={x}>{t(`lms.difficulty.${x}`)}</option>)}</select></Field>
      <Field label={t('lms.searchQuestion')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
      <div className="wide capped">
        {shown.length === 0 ? <p className="empty">{t('lms.noQuestions')}</p> : <label className="check"><input type="checkbox" checked={all} onChange={() => setChosen(all ? [] : shown.map((q) => q.id))} /><b>{t('lms.chooseAll')}</b></label>}
        {shown.map((q) => <label key={q.id} className="check block"><input type="checkbox" checked={chosen.includes(q.id)} onChange={() => setChosen(chosen.includes(q.id) ? chosen.filter((x) => x !== q.id) : [...chosen, q.id])} />{q.data.text} <small><Kind q={q.data} /></small></label>)}
      </div>
    </FormDialog>
  );
}
