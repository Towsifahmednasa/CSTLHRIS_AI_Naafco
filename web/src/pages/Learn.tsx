import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, download, fileUrl, useApi, type FilePreview, type Learn, type LearnItem, type PackagePlay, type TrainingFile } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Loaded, Page, useSend } from '../ui';
import { MyClasses } from './Classes';
import { DueStatus, Stars, StarsDialog, useLength } from './Training';

const isMedia = (file?: TrainingFile) => !!file && /^(video|audio)\//.test(file.contentType);

/** One training as the learner goes through it: the parts on the left, the open one on the right. */
export function LearnPage() {
  const { id } = useParams();
  const learn = useApi<Learn>(`/training/learn/${id}`);
  return <Loaded query={learn}>{(l) => <Player key={l.id} learn={l} />}</Loaded>;
}

function Player({ learn: l }: { learn: Learn }) {
  const { t, date } = useI18n();
  const length = useLength();
  const items = l.sections.flatMap((s) => s.items);
  const [current, setCurrent] = useState(() => (items.find((i) => i.id === l.lastItem && !i.isDone) ?? items.find((i) => !i.isDone) ?? items[0]).id);
  const [rating, setRating] = useState(false);
  const item = items.find((i) => i.id === current) ?? items[0];
  const next = items[items.indexOf(item) + 1];
  const isLocked = l.after.length > 0;
  return (
    <Page title={l.title} note={<>{length(l.minutes)} · {t('version', { n: l.number })}{l.state === 'Open' && l.due && <> · <DueStatus due={l.due} isLate={l.due < new Date().toLocaleDateString('sv-SE')} /></>}</>} actions={<Link to="/training">{t('lms.back')}</Link>}>
      {l.about && <p className="long bar-above">{l.about}</p>}
      {l.note && l.state === 'Open' && <p className="notice">{t('lms.whatIsNew')}: {l.note}</p>}
      {isLocked && <p className="notice">{t('lms.after', { names: l.after.join(', ') })}</p>}
      {l.state === 'Done' && (
        <Card>
          <div className="clock"><div><strong>{t('lms.finished')}</strong><Facts items={[[t('lms.finishedOn'), date(l.doneOn!)], [t('lms.validUntil'), l.validUntil && date(l.validUntil)], [t('lms.yourOpinion'), l.stars && <Stars value={l.stars} />]]} /></div>
            <button onClick={() => setRating(true)}>{t('lms.sayOpinion')}</button>
            {l.certificateId && <Link className="button primary" to={`/training/certificates/${l.certificateId}`}>{t('lms.certificate')}</Link>}</div>
        </Card>
      )}
      {l.state === 'Open' && l.isLearnt && l.needsExam && <p className="notice">{t('lms.contentDone')} <Link to="/training?tab=exams">{t('lms.toExam')}</Link></p>}
      <MyClasses enrolment={l.id} isOpen={l.state === 'Open' && !l.isLearnt && !isLocked} />
      <div className="player">
        <section className="card">
          {l.sections.map((s) => (
            <div key={s.id}>
              <h3>{s.title}</h3>
              <ul>{s.items.map((i) => (
                <li key={i.id}><button className="link" aria-current={i === item || undefined} disabled={isLocked} onClick={() => setCurrent(i.id)}><span className={i.isDone ? 'tick done' : 'tick'} aria-label={i.isDone ? t('lms.finished') : undefined}>{i.isDone ? '✓' : ''}</span>{i.title}{!i.isRequired && <small> {t('lms.optional')}</small>}</button></li>
              ))}</ul>
            </div>
          ))}
        </section>
        {!isLocked && <ItemPane key={item.id} enrolment={l.id} item={item} file={l.files.find((f) => f.id === item.fileId)} isOpen={l.state === 'Open'} onNext={next && (() => setCurrent(next.id))} />}
      </div>
      {rating && <StarsDialog title={t('lms.sayOpinion')} note={t('lms.opinionNote')} path={`/training/learn/${l.id}/opinion`} stars={l.stars} text={l.opinion} onClose={() => setRating(false)} />}
    </Page>
  );
}

/** Tells the server every few seconds that somebody is here. The server decides how much time counts. */
function ItemPane({ enrolment, item, file, isOpen, onNext }: { enrolment: string; item: LearnItem; file?: TrainingFile; isOpen: boolean; onNext?: () => void }) {
  const { t } = useI18n();
  const media = isMedia(file);
  const player = useRef<HTMLMediaElement>(null);
  const [spent, setSpent] = useState(item.spent);
  const client = useQueryClient();
  const since = useRef(Date.now());
  const path = `/training/learn/${enrolment}/items/${item.id}`;
  const [picked, setPicked] = useState<number[]>([]);
  const body = (isDone: boolean) => {
    const seconds = Math.min(60, Math.round((Date.now() - since.current) / 1000));
    since.current = Date.now();
    return { seconds, place: Math.round(player.current?.currentTime ?? 0), isDone, ...(item.kind === 'Question' && { picked }) };
  };
  const report = () => api.post<{ spent: number }>(path, body(false)).then((r) => setSpent(r.spent), () => {}); // the next one brings it
  const done = useSend(() => api.post(path, body(true)));
  const isWatching = () => !document.hidden && (!media || (!!player.current && !player.current.paused));

  useEffect(() => {
    if (!isOpen || item.isDone) return;
    since.current = Date.now();
    report();
    const timer = setInterval(() => (isWatching() ? report() : (since.current = Date.now())), 10_000);
    return () => {
      clearInterval(timer);
      if (isWatching()) report().then(() => client.invalidateQueries({ queryKey: [`/training/learn/${enrolment}`] }));
    };
  }, [isOpen, item.isDone]);

  const [now, setNow] = useState(spent);
  useEffect(() => setNow(spent), [spent]);
  useEffect(() => {
    if (!isOpen || item.isDone || media) return;
    const timer = setInterval(() => !document.hidden && setNow((x) => x + 1), 1000);
    return () => clearInterval(timer);
  }, [isOpen, item.isDone, media]);
  const left = media ? 0 : item.seconds - now;
  return (
    <section className="card">
      <div className="card-head"><h2>{item.title}</h2>{file && item.kind === 'File' && <button onClick={() => download(`/training/files/${file.id}`, file.name)}>{t('lms.download')}</button>}</div>
      {item.kind === 'Text' && <p className="long">{item.text}</p>}
      {item.kind === 'Link' && <p><a className="button primary" href={item.url!} target="_blank" rel="noopener noreferrer">{t('lms.openLink')}</a> <small>{item.url}</small></p>}
      {item.kind === 'Question' && (
        <fieldset className="plain">
          <legend className="long"><b>{item.text}</b></legend>
          {!item.isDone && item.answersWanted! > 1 && <p className="hint">{t('lms.pickSeveral')}</p>}
          <div className="choices">{item.options!.map((o, i) => (
            <label key={i}>
              <input type={item.answersWanted === 1 ? 'radio' : 'checkbox'} name={item.id} disabled={item.isDone || !isOpen} checked={item.isDone ? !!item.right?.includes(i) : picked.includes(i)}
                onChange={(e) => setPicked(item.answersWanted === 1 ? [i] : e.target.checked ? [...picked, i] : picked.filter((x) => x !== i))} />{o}
            </label>
          ))}</div>
          {item.isDone && item.why && <p className="notice">{item.why}</p>}
        </fieldset>
      )}
      {item.kind === 'Package' && <PackageView path={path + '/package'} keeps={isOpen} onDone={() => isOpen && !item.isDone && done.mutate(undefined)} />}
      {file && item.kind === 'File' && <FileView file={file} player={player} from={item.place} onEnded={() => isOpen && !item.isDone && done.mutate(undefined)} />}
      <ErrorNote error={done.error} />
      <div className="actions end">
        {item.isDone ? <span className="status good">{t('lms.finished')}</span> : isOpen && (
          <>
            {media ? <span className="hint">{t('lms.watchToEnd')}</span> : left > 0 && <span className="hint" role="timer">{t('lms.stillToGo', { time: clockOf(left) })}</span>}
            <button className="primary" disabled={left > 0 || done.isPending || (item.kind === 'Question' && picked.length === 0)} onClick={() => done.mutate(undefined)}>{t(item.kind === 'Question' ? 'lms.checkAnswer' : 'lms.markDone')}</button>
          </>
        )}
        {onNext && <button onClick={onNext}>{t('next')}</button>}
      </div>
    </section>
  );
}

/**
 * Plays a SCORM package. Its pages run shut in, so that they reach nothing of this application, and say by messages how far the learner is.
 * Only a message that knows the secret of its own address counts.
 */
export function PackageView({ path, keeps = false, onDone }: { path: string; keeps?: boolean; onDone?: () => void }) {
  const { t } = useI18n();
  const play = useQuery({ queryKey: ['package', path], queryFn: () => api.get<PackagePlay>(path), staleTime: Infinity, refetchOnWindowFocus: false });
  const [at, setAt] = useState(0);
  const [done, setDone] = useState<string[]>([]);
  const units = play.data?.units;
  const finish = useRef(onDone);
  finish.current = onDone;
  useEffect(() => {
    if (!units) return;
    const before = units.filter((u) => u.isDone).map((u) => u.id);
    setDone(before);
    const listen = async (event: MessageEvent) => {
      const unit = units.find((u) => u.ticket === event.data?.scorm && u.id === event.data?.unit);
      if (!unit || !keeps) return;
      const data = event.data.data as Record<string, string>;
      await api.post(path, { unitId: unit.id, data }).catch(() => {}); // the next message brings everything again
      const isDone = ['passed', 'completed'].includes(data['cmi.core.lesson_status']) || data['cmi.success_status'] === 'passed' || (data['cmi.completion_status'] === 'completed' && data['cmi.success_status'] !== 'failed');
      if (!isDone || before.includes(unit.id)) return;
      before.push(unit.id);
      setDone([...before]);
      if (units.every((u) => before.includes(u.id))) finish.current?.();
    };
    window.addEventListener('message', listen);
    return () => window.removeEventListener('message', listen);
  }, [units, keeps, path]);
  return (
    <Loaded query={play}>{(p) => (
      <>
        {p.units.length > 1 && <div className="actions" role="tablist">{p.units.map((u, i) => <button key={u.id} role="tab" aria-selected={i === at} className={i === at ? 'primary' : ''} onClick={() => setAt(i)}>{done.includes(u.id) && '✓ '}{u.title}</button>)}</div>}
        <iframe key={p.units[at].id} className="viewer tall" src={p.units[at].url} title={p.units[at].title} sandbox="allow-scripts allow-forms allow-popups allow-modals" allow="autoplay; fullscreen" />
        <p className="hint">{t('lms.packageNote')}</p>
      </>
    )}</Loaded>
  );
}

/** 125 seconds as 2:05. */
export const clockOf = (seconds: number) => `${Math.floor(Math.max(0, seconds) / 60)}:${String(Math.max(0, seconds) % 60).padStart(2, '0')}`;

/** Shows a file without the program that made it. What cannot be shown can be saved. */
export function FileView({ file, player, from = 0, onEnded }: { file: TrainingFile; player?: React.RefObject<HTMLMediaElement | null>; from?: number; onEnded?: () => void }) {
  const { t } = useI18n();
  const [url, setUrl] = useState<string>();
  const [error, setError] = useState<unknown>();
  const isPicture = file.contentType.startsWith('image/');
  const isPdf = file.contentType === 'application/pdf';
  const media = isMedia(file);
  useEffect(() => {
    let [current, made] = [true, ''];
    if (media) api.post<{ url: string }>(`/training/files/${file.id}/ticket`, {}).then((r) => current && setUrl(r.url), setError);
    else if (isPicture || isPdf) fileUrl(`/training/files/${file.id}`).then((r) => { made = r; if (current) setUrl(r); else URL.revokeObjectURL(r); }, setError);
    return () => { current = false; if (made) URL.revokeObjectURL(made); };
  }, [file.id]);
  if (error) return <ErrorNote error={error} />;
  if (!media && !isPicture && !isPdf) return <TextView file={file} />;
  if (!url) return <p className="empty">{t('loading')}</p>;
  if (isPicture) return <img className="viewer" src={url} alt={file.name} />;
  if (isPdf) return <iframe className="viewer tall" src={url} title={file.name} />;
  const Player = file.contentType.startsWith('video/') ? 'video' : 'audio';
  return <Player ref={player as React.RefObject<never>} className="viewer" src={url} controls preload="metadata" onEnded={onEnded} onLoadedMetadata={(e) => { if (from > 0 && from < e.currentTarget.duration - 5) e.currentTarget.currentTime = from; }} />;
}

function TextView({ file }: { file: TrainingFile }) {
  const { t, n } = useI18n();
  const preview = useApi<FilePreview>(`/training/files/${file.id}/preview`);
  return (
    <Loaded query={preview}>{(p) => !p.canShow ? <p className="empty">{t('lms.cannotShow')}</p> : (
      <div className="paper-view">
        {p.pages.map((page, i) => <section key={i}><small>{p.pages.length > 1 && n(i + 1)}</small><p className="long">{page}</p></section>)}
        {p.sheets.map((s) => (
          <section key={s.name}><h3>{s.name}</h3><div className="scroll"><table><tbody>{s.rows.map((row, i) => <tr key={i}>{row.map((cell, k) => <td key={k}>{cell}</td>)}</tr>)}</tbody></table></div>{s.isCut && <p className="hint">{t('lms.sheetCut')}</p>}</section>
        ))}
      </div>
    )}</Loaded>
  );
}
