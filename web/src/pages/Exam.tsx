import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { api, ApiError, download, useApi, type Answer, type ExamResult, type Paper, type PaperQuestion } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, useMessage, useSend } from '../ui';
import { clockOf } from './Learn';

/** The words of an option. Yes and no come from the program, everything else from whoever wrote the question. */
export function useOption() {
  const { t } = useI18n();
  return (type: PaperQuestion['type'], text: string) => (type === 'TrueFalse' ? t(text === 'True' ? 'lms.true' : 'lms.false') : text);
}

const isAnswered = (a?: Answer) => !!a && (!!a.fileId || !!a.texts?.some((x) => x.trim()) || !!a.picks?.some((row) => row.length));

export function ExamPage() {
  const { id } = useParams();
  const { t } = useI18n();
  const paper = useApi<Paper>(`/exams/attempts/${id}`);
  return (
    <Loaded query={paper}>{(p) => p.sections ? <Sheet key={p.id} paper={p} /> : (
      <Page title={p.title}><Card><p className="empty">{t('lms.handedIn')}<br /><Link className="button primary" to={`/training/results/${p.id}`}>{t('lms.toResult')}</Link></p></Card></Page>
    )}</Loaded>
  );
}

function Sheet({ paper: p }: { paper: Paper }) {
  const { t, n } = useI18n();
  const navigate = useNavigate();
  const questions = useMemo(() => p.sections!.flatMap((s) => s.questions), [p.id]);
  const [answers, setAnswers] = useState<Record<string, Answer>>(() => Object.fromEntries((p.answers ?? []).map((a) => [a.of, a])));
  const [files, setFiles] = useState(() => Object.fromEntries((p.files ?? []).map((f) => [f.id, f.name])));
  const [state, setState] = useState<'saved' | 'saving' | 'unsaved'>('saved');
  const [asking, setAsking] = useState(false);
  // The clock of this computer may be wrong. What counts is how much later the end is than now on the server.
  const end = useRef(Date.now() + Date.parse(p.endsAt) - Date.parse(p.now));
  const [left, setLeft] = useState(() => Math.ceil((end.current - Date.now()) / 1000));
  const latest = useRef(answers);
  latest.current = answers;
  const isOver = useRef(false);
  const body = () => ({ answers: Object.values(latest.current).filter(isAnswered) });
  const toResult = () => navigate(`/training/results/${p.id}`, { replace: true });
  const handIn = useSend(() => api.post(`/exams/attempts/${p.id}/submit`, body()), toResult);

  // Every change is saved after a moment of rest, one after the other, and again until it works.
  const [changes, setChanges] = useState(0);
  const sending = useRef<Promise<unknown>>(Promise.resolve());
  useEffect(() => {
    if (changes === 0) return;
    setState('saving');
    let current = true;
    const save = () => {
      sending.current = sending.current.then(() => {
        if (!current || isOver.current) return;
        return api.put(`/exams/attempts/${p.id}/answers`, body()).then(() => { if (current) setState('saved'); }, (error) => {
          if (!current) return;
          setState('unsaved');
          if (error instanceof ApiError && error.status === 409) toResult(); // the time was over, or it was handed in from another window
          else timer = setTimeout(save, 4000);
        });
      });
    };
    let timer = setTimeout(save, 1200);
    return () => { current = false; clearTimeout(timer); };
  }, [changes]);

  const finish = () => {
    isOver.current = true;
    sending.current.then(() => handIn.mutate(undefined, { onError: (error) => { if (error instanceof ApiError && error.status === 409) toResult(); else isOver.current = false; } }));
  };
  useEffect(() => {
    const timer = setInterval(() => {
      const rest = Math.ceil((end.current - Date.now()) / 1000);
      setLeft(rest);
      if (rest <= 0) { clearInterval(timer); finish(); }
    }, 500);
    const away = () => { if (document.hidden && !isOver.current) api.post(`/exams/attempts/${p.id}/away`, {}).catch(() => {}); };
    document.addEventListener('visibilitychange', away);
    return () => { clearInterval(timer); document.removeEventListener('visibilitychange', away); };
  }, []);

  const set = (answer: Answer) => { setAnswers({ ...answers, [answer.of]: answer }); setChanges(changes + 1); };
  const open = questions.filter((q) => !isAnswered(answers[q.id])).length;
  return (
    <Page title={p.title} note={t('lms.attemptN', { n: p.number })}>
      <div className="exam-bar">
        <strong role="timer" className={left < 60 ? 'hurry' : undefined}>{clockOf(left)}</strong>
        <span>{t('lms.answeredOf', { n: questions.length - open, all: questions.length })}</span>
        <span className={`status ${state === 'unsaved' ? 'bad' : state === 'saved' ? 'good' : ''}`} role="status">{t(`lms.save.${state}`)}</span>
        <button className="primary" disabled={handIn.isPending} onClick={() => setAsking(true)}>{t('lms.handIn')}</button>
      </div>
      <ErrorNote error={handIn.error} />
      {p.instructions && <p className="notice long">{p.instructions}</p>}
      <nav className="numbers" aria-label={t('lms.questions')}>{questions.map((q, i) => <a key={q.id} href={`#q${i}`} className={isAnswered(answers[q.id]) ? 'done' : undefined} onClick={(e) => { e.preventDefault(); document.getElementById(`q${i}`)?.scrollIntoView({ block: 'center', behavior: 'smooth' }); }}>{n(i + 1)}</a>)}</nav>
      {p.sections!.map((s) => (
        <section key={s.id}>
          {p.sections!.length > 1 && <h2 className="part">{s.title}</h2>}
          {s.about && <p className="hint long">{s.about}</p>}
          {s.questions.map((q) => (
            <fieldset key={q.id} id={`q${questions.indexOf(q)}`} className="card question-card" disabled={handIn.isPending}>
              <legend><b>{n(questions.indexOf(q) + 1)}.</b> <span className="long">{q.text}</span></legend>
              <small>{t('lms.marksN', { n: q.marks })}</small>
              <Input q={q} answer={answers[q.id] ?? { of: q.id }} onChange={set} attempt={p.id} fileName={files[answers[q.id]?.fileId ?? '']} onFile={(f) => setFiles({ ...files, [f.id]: f.name })} />
            </fieldset>
          ))}
        </section>
      ))}
      {asking && (
        <FormDialog title={t('lms.handIn')} submit={t('lms.handInNow')} onClose={() => setAsking(false)} error={handIn.error} busy={handIn.isPending} onSubmit={finish}>
          <p className="wide">{open > 0 ? t('lms.stillOpen', { n: open }) : t('lms.allAnswered')}</p>
          <p className="wide hint">{t('lms.handInNote')}</p>
        </FormDialog>
      )}
    </Page>
  );
}

/** The field for one question, whatever its kind. */
export function Input({ q, answer: a, onChange, attempt, fileName, onFile }: {
  q: PaperQuestion; answer: Answer; onChange: (answer: Answer) => void; attempt?: string; fileName?: string; onFile?: (file: { id: string; name: string }) => void;
}) {
  const { t } = useI18n();
  const option = useOption();
  const upload = useSend((file: File) => {
    const form = new FormData();
    form.append('file', file);
    return api.post<{ id: string; name: string }>(`/exams/attempts/${attempt}/files`, form);
  }, (file) => { onFile?.(file); onChange({ of: a.of, fileId: file.id }); });
  const rows = Math.max(1, q.rows.length);
  const picks = Array.from({ length: rows }, (_, i) => a.picks?.[i] ?? []);
  const pick = (row: number, places: number[]) => onChange({ of: a.of, picks: picks.map((p, i) => (i === row ? places : p)) });
  const toggle = (row: number, place: number) => pick(row, picks[row].includes(place) ? picks[row].filter((x) => x !== place) : [...picks[row], place]);
  const texts = Array.from({ length: rows }, (_, i) => a.texts?.[i] ?? '');
  const write = (row: number, value: string) => onChange({ of: a.of, texts: texts.map((x, i) => (i === row ? value : x)) });
  switch (q.type) {
    case 'SingleChoice':
    case 'TrueFalse':
      return <div className="choices">{q.options.map((o, i) => <label key={i}><input type="radio" name={a.of} checked={picks[0][0] === i} onChange={() => pick(0, [i])} />{option(q.type, o)}</label>)}</div>;
    case 'Checkboxes':
      return <div className="choices"><small>{t('lms.severalRight')}</small>{q.options.map((o, i) => <label key={i}><input type="checkbox" checked={picks[0].includes(i)} onChange={() => toggle(0, i)} />{o}</label>)}</div>;
    case 'Dropdown':
      return <select className="fit-content" aria-label={q.text} value={picks[0][0] ?? ''} onChange={(e) => pick(0, e.target.value === '' ? [] : [Number(e.target.value)])}><option value="">{t('choose')}</option>{q.options.map((o, i) => <option key={i} value={i}>{o}</option>)}</select>;
    case 'Rating':
      return <div className="scale-choice">{q.options.map((o, i) => <button key={i} type="button" aria-pressed={picks[0][0] === i} onClick={() => pick(0, [i])}>{o}</button>)}</div>;
    case 'ChoiceGrid':
    case 'CheckboxGrid':
      return (
        <div className="scroll"><table className="grid"><thead><tr><td />{q.options.map((o) => <th key={o}>{o}</th>)}</tr></thead>
          <tbody>{q.rows.map((r, row) => <tr key={r}><th scope="row">{r}</th>{q.options.map((o, i) => (
            <td key={o}><input aria-label={`${r}: ${o}`} type={q.type === 'ChoiceGrid' ? 'radio' : 'checkbox'} name={`${a.of}-${row}`} checked={picks[row].includes(i)} onChange={() => (q.type === 'ChoiceGrid' ? pick(row, [i]) : toggle(row, i))} /></td>
          ))}</tr>)}</tbody></table></div>
      );
    case 'Matching':
      return <div className="pairs">{q.rows.map((r, row) => <label key={r}><span>{r}</span><select value={picks[row][0] ?? ''} onChange={(e) => pick(row, e.target.value === '' ? [] : [Number(e.target.value)])}><option value="">{t('choose')}</option>{q.options.map((o, i) => <option key={i} value={i}>{o}</option>)}</select></label>)}</div>;
    case 'FillBlanks':
      return <div className="pairs">{q.rows.map((r, row) => <label key={r}><span>{r}</span><input maxLength={500} value={texts[row]} onChange={(e) => write(row, e.target.value)} /></label>)}</div>;
    case 'ShortAnswer':
      return <input aria-label={q.text} maxLength={500} value={texts[0]} onChange={(e) => write(0, e.target.value)} />;
    case 'Paragraph':
      return <textarea aria-label={q.text} maxLength={10000} rows={6} value={texts[0]} onChange={(e) => write(0, e.target.value)} />;
    case 'FileUpload':
      return (
        <div>
          {attempt && <input type="file" aria-label={q.text} disabled={upload.isPending} onChange={(e) => e.target.files?.[0] && upload.mutate(e.target.files[0])} />}
          <p className="hint">{upload.isPending ? t('lms.uploading') : fileName ? t('lms.fileGiven', { name: fileName }) : t('lms.answerFileNote')}</p><ErrorNote error={upload.error} />
        </div>
      );
  }
}

/** What came out. A trainer marks here what the program cannot. */
export function ResultPage() {
  const { id } = useParams();
  const result = useApi<ExamResult>(`/exams/attempts/${id}/result`);
  return <Loaded query={result}>{(r) => <Result key={r.id + r.state} result={r} />}</Loaded>;
}

function Result({ result: r }: { result: ExamResult }) {
  const { t, n, time } = useI18n();
  const message = useMessage();
  const [marks, setMarks] = useState<Record<string, { points: string; note: string }>>(() => Object.fromEntries(r.questions.filter((q) => q.needsMark).map((q) => [q.id, { points: q.points === null ? '' : String(q.points), note: q.note ?? '' }])));
  const save = useSend(() => api.put(`/exams/marking/${r.id}`, { marks: Object.entries(marks).filter(([, m]) => m.points !== '').map(([of, m]) => ({ of, points: Number(m.points), note: m.note || null })) }), () => message(t('saved')));
  const again = useSend(() => api.post(`/exams/attempts/${r.id}/again`, {}), () => message(t('lms.attemptGiven')));
  return (
    <Page title={r.title} note={<>{!r.isMine && `${r.employee} · `}{t('lms.attemptN', { n: r.number })}{r.handedInAt && ` · ${time(r.handedInAt)}`}</>}
      actions={r.isMine ? <Link to="/training?tab=exams">{t('lms.back')}</Link> : r.state === 'Marked' && !r.isPassed && <button disabled={again.isPending} onClick={() => again.mutate(undefined)}>{t('lms.oneMoreAttempt')}</button>}>
      <ErrorNote error={again.error} />
      <Card>
        {r.state === 'Waiting' && <p className="notice">{t(r.canMark ? 'lms.markThese' : 'lms.waitsForMarks')}</p>}
        <Facts items={[
          [t('lms.result'), r.isPassed !== null && <span className={`status ${r.isPassed ? 'good' : 'bad'}`}>{t(r.isPassed ? 'lms.passed' : 'lms.notPassed')}</span>], [t('lms.marks'), r.score !== null && `${n(r.score)} / ${n(r.most)}`],
          [t('lms.percent'), r.percent !== null && <b>{t('percent', { n: r.percent })}</b>], [t('lms.toPass'), t('percent', { n: r.passPercent })],
          ...(r.markedByName ? [[t('lms.markedBy'), r.markedByName] as [string, string]] : []), ...(r.timesAway !== null ? [[t('lms.timesAway'), n(r.timesAway)] as [string, string]] : []),
        ]} />
        {(r.timesAway ?? 0) > 0 && <p className="hint">{t('lms.timesAwayNote')}</p>}
      </Card>
      {r.questions.map((q, i) => (
        <section key={q.id} className="card question-card">
          <div className="card-head"><p className="long"><b>{n(i + 1)}.</b> {q.text}</p><span className={`status ${q.points === null ? 'wait' : q.points >= q.marks ? 'good' : q.points > 0 ? 'wait' : 'bad'}`}>{q.points === null ? t('lms.marksN', { n: q.marks }) : `${n(q.points)} / ${n(q.marks)}`}</span></div>
          <Given q={q} files={r.files} />
          {q.explanation && <p className="notice long">{q.explanation}</p>}
          {!r.canMark && q.note && <p><small>{t('lms.remark')}</small><br />{q.note}</p>}
          {r.canMark && q.needsMark && <MarkForm attempt={r.id} canDraft={r.canDraft && !q.fileId} q={q} value={marks[q.id]} onChange={(value) => setMarks({ ...marks, [q.id]: value })} />}
        </section>
      ))}
      {r.canMark && <div className="decision"><ErrorNote error={save.error} /><div className="actions end"><button className="primary" disabled={save.isPending} onClick={() => save.mutate(undefined)}>{t('lms.saveMarks')}</button></div><p className="hint">{t('lms.saveMarksNote')}</p></div>}
    </Page>
  );
}

type Marked = ExamResult['questions'][number];

function Given({ q, files }: { q: Marked; files: ExamResult['files'] }) {
  const { t } = useI18n();
  const option = useOption();
  const file = files.find((f) => f.id === q.fileId);
  const words = (row?: number[]) => row?.map((i) => option(q.type, q.options[i])).join(', ');
  if (q.type === 'FileUpload') return file ? <button className="link" onClick={() => download(`/training/files/${file.id}`, file.name)}>{file.name}</button> : <p className="hint">{t('lms.noAnswer')}</p>;
  if (q.type === 'Paragraph' || (q.type === 'ShortAnswer' && !q.words?.[0]?.length)) return <><p className="long given-text">{q.texts?.[0] || <span className="hint">{t('lms.noAnswer')}</span>}</p>{q.guide && <p className="hint long">{t('lms.guide')}: {q.guide}</p>}</>;
  if (['SingleChoice', 'Checkboxes', 'Dropdown', 'TrueFalse', 'Rating'].includes(q.type))
    return (
      <ul className="given-options">{q.options.map((o, i) => {
        const [chosen, right] = [!!q.picks?.[0]?.includes(i), !!q.right?.[0]?.includes(i)];
        return <li key={o} className={q.right?.length ? (right ? 'right' : chosen ? 'wrong' : undefined) : chosen ? 'chosen' : undefined}>{option(q.type, o)}{chosen && <small> · {t('lms.yourAnswer')}</small>}{right && <small> · {t('lms.rightAnswer')}</small>}</li>;
      })}</ul>
    );
  const lines = q.type === 'ShortAnswer' ? [''] : q.rows;
  return (
    <div className="scroll"><table>
      <thead><tr>{lines[0] && <td />}<th>{t('lms.yourAnswer')}</th>{(q.right || q.words) && <th>{t('lms.rightAnswer')}</th>}</tr></thead>
      <tbody>{lines.map((r, i) => <tr key={i}>{r && <th scope="row">{r}</th>}<td>{(q.options.length ? words(q.picks?.[i]) : q.texts?.[i]) || '–'}</td>{(q.right || q.words) && <td>{q.options.length ? words(q.right?.[i]) : q.words?.[i]?.join(' / ')}</td>}</tr>)}</tbody>
    </table></div>
  );
}

function MarkForm({ attempt, q, value, onChange, canDraft }: { attempt: string; q: Marked; value: { points: string; note: string }; onChange: (value: { points: string; note: string }) => void; canDraft: boolean }) {
  const { t } = useI18n();
  const help = useSend(() => api.post<{ feedback: string; covered: string[]; missing: string[] }>(`/exams/marking/${attempt}/help/${q.id}`, {}));
  return (
    <div className="line">
      <div className="form">
        <Field label={t('lms.pointsUpTo', { n: q.marks })}><input type="number" min={0} max={q.marks} step={0.25} value={value.points} onChange={(e) => onChange({ ...value, points: e.target.value })} /></Field>
        <Field label={t('lms.remark')}><input maxLength={2000} value={value.note} onChange={(e) => onChange({ ...value, note: e.target.value })} /></Field>
      </div>
      {canDraft && !help.data && <button type="button" className="link" disabled={help.isPending} onClick={() => help.mutate(undefined)}>{t(help.isPending ? 'thinking' : 'lms.askHelp')}</button>}
      <ErrorNote error={help.error} />
      {help.data && (
        <>
          <p className="hint">{t('lms.helpNote')}</p>
          {help.data.covered.length > 0 && <p><small>{t('lms.covered')}</small><br />{help.data.covered.join(' · ')}</p>}
          {help.data.missing.length > 0 && <p><small>{t('lms.missing')}</small><br />{help.data.missing.join(' · ')}</p>}
          <p>{help.data.feedback} <button type="button" className="link" onClick={() => onChange({ ...value, note: help.data!.feedback })}>{t('lms.useAsRemark')}</button></p>
        </>
      )}
    </div>
  );
}
