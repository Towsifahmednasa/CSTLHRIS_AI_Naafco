import { useState } from 'react';
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  api, useApi, type CertificateList, type ContentItem, type ContentSection, type ContentVersion, type CourseData, type CourseDetail, type CourseRow, type LearningPath, type TrainingFile, type TrainingReport, type TrainingRule, type TrainingSetup,
} from '../api';
import { useI18n } from '../i18n';
import { MoreInputs, readMore, useMoreFacts } from '../more';
import { Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, newId, Page, Pager, PersonPicker, Status, Tabs, today, useDelayed, useMessage, useSave, useSend, type Choice } from '../ui';
import { AudienceForm, isSomebody, nobody, useAudienceText } from './Audience';
import { FileView, PackageView } from './Learn';
import { Classes } from './Classes';
import { CertificateStatus, People, Stars, useLength } from './Training';

const tabs = ['courses', 'paths', 'assignments', 'people', 'certificates', 'report', 'settings'] as const;

export function TrainingAdmin() {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const tab = tabs.find((x) => x === params.get('tab')) ?? 'courses';
  const setup = useApi<TrainingSetup>('/training/setup');
  return (
    <Page title={t('trainingAdmin')} note={t('trainingAdminNote')}>
      <Tabs names={tabs.map((x) => [x, t(`lms.tab.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      <Loaded query={setup}>{(s) => (
        <>
          {tab === 'courses' && <Courses setup={s} />}
          {tab === 'paths' && <Paths setup={s} />}
          {tab === 'assignments' && <Rules setup={s} />}
          {tab === 'people' && <People />}
          {tab === 'certificates' && <Certificates />}
          {tab === 'report' && <Report />}
          {tab === 'settings' && <Settings key={JSON.stringify(s.settings)} setup={s} />}
        </>
      )}</Loaded>
    </Page>
  );
}

function Courses({ setup }: { setup: TrainingSetup }) {
  const { t, n } = useI18n();
  const length = useLength();
  const navigate = useNavigate();
  const [adding, setAdding] = useState(false);
  const [search, setSearch] = useState('');
  const list = useApi<CourseRow[]>('/training/courses');
  return (
    <Card title={t('lms.tab.courses')} actions={<button className="primary" onClick={() => setAdding(true)}>{t('lms.newCourse')}</button>}>
      <div className="filters"><Field label={t('lms.searchTraining')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field></div>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('lms.noCourses')}</p> : (
        <div className="scroll">
          <table>
            <thead><tr><th>{t('lms.course')}</th><th>{t('lms.content')}</th><th className="num">{t('lms.openN')}</th><th className="num">{t('lms.finished')}</th></tr></thead>
            <tbody>
              {all.filter((c) => `${c.title} ${c.code} ${c.category}`.toLowerCase().includes(search.trim().toLowerCase())).map((c) => (
                <tr key={c.id}>
                  <td><Link to={`/training-admin/courses/${c.id}`}><b>{c.title}</b></Link><br /><small>{c.code} · {c.category} · {length(c.minutes)}{c.isMandatory && ` · ${t('lms.mandatory')}`}{c.isOpen && ` · ${t('lms.inCatalogue')}`}</small></td>
                  <td>{c.isRetired ? <span className="status">{t('Closed')}</span> : <>{c.version ? t('version', { n: c.version }) : t('lms.notPublished')}{c.hasDraft && <> <span className="status wait">{t('lms.nextVersion')}</span></>}</>}</td>
                  <td className="num">{n(c.open)}</td><td className="num">{n(c.done)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}</Loaded>
      {adding && <CourseDialog setup={setup} onClose={() => setAdding(false)} onSaved={(id) => navigate(`/training-admin/courses/${id}`)} />}
    </Card>
  );
}

function CourseDialog({ setup, course, about, onClose, onSaved }: { setup: TrainingSetup; course?: CourseDetail; about?: string; onClose: () => void; onSaved?: (id: string) => void }) {
  const { t } = useI18n();
  const d: Partial<CourseData> = course?.data ?? {};
  const [owner, setOwner] = useState<Choice | null>(d.ownerId ? { id: d.ownerId, name: course!.owner ?? '–' } : null);
  const [certificate, setCertificate] = useState(d.givesCertificate ?? true);
  const save = useSave((form) => {
    const data = {
      title: form.get('title'), titleBn: form.get('titleBn') || null, category: form.get('category'), categoryBn: form.get('categoryBn') || null, about: form.get('about') || null, aboutBn: form.get('aboutBn') || null,
      isMandatory: form.has('isMandatory'), isOpen: form.has('isOpen'), minutes: Number(form.get('minutes')), ownerId: owner?.id ?? null, needs: form.getAll('needs'), skills: form.getAll('skills'),
      givesCertificate: certificate, mustRelease: certificate && form.has('mustRelease'), validMonths: form.get('validMonths') ? Number(form.get('validMonths')) : null, isRetired: form.has('isRetired'), ...readMore('courseMore', form),
    };
    return course ? api.put<{ id: string }>(`/training/courses/${course.id}`, data) : api.post<{ id: string }>('/training/courses', { code: form.get('code'), data });
  }, ({ id }) => { onClose(); onSaved?.(id); });
  return (
    <FormDialog title={t(course ? 'lms.course' : 'lms.newCourse')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('code')}><input name="code" required maxLength={30} disabled={!!course} defaultValue={course?.code} /></Field>
      <Field label={t('lms.minutesNeeded')}><input name="minutes" type="number" min={1} max={6000} required defaultValue={d.minutes ?? 30} /></Field>
      <Field label={t('nameEn')}><input name="title" required maxLength={200} defaultValue={d.title} /></Field>
      <Field label={t('nameBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={d.titleBn ?? ''} /></Field>
      <Field label={t('lms.categoryEn')}><input name="category" required maxLength={200} list="course-categories" defaultValue={d.category} /></Field>
      <Field label={t('lms.categoryBn')}><input name="categoryBn" lang="bn" maxLength={200} defaultValue={d.categoryBn ?? ''} /></Field>
      <div className="wide"><Field label={t('lms.aboutEn')}><textarea name="about" maxLength={2000} defaultValue={about ?? d.about ?? ''} /></Field>{about && <small>{t('lms.draftedByAi')}</small>}</div>
      <div className="wide"><Field label={t('lms.aboutBn')}><textarea name="aboutBn" lang="bn" maxLength={2000} defaultValue={d.aboutBn ?? ''} /></Field></div>
      <PersonPicker label={t('lms.owner')} value={owner} onChange={setOwner} />
      <Field label={t('lms.validMonths')}><input name="validMonths" type="number" min={1} max={120} defaultValue={d.validMonths ?? ''} placeholder={t('noEnd')} /></Field>
      <MoreInputs form="courseMore" start={d} />
      <div className="wide columns-2">
        <Check name="isMandatory" on={d.isMandatory}>{t('lms.mandatoryNote')}</Check><Check name="isOpen" on={d.isOpen ?? true}>{t('lms.openNote')}</Check>
        <label className="check"><input type="checkbox" checked={certificate} onChange={(e) => setCertificate(e.target.checked)} />{t('lms.givesCertificate')}</label>
        {certificate && <Check name="mustRelease" on={d.mustRelease}>{t('lms.mustRelease')}</Check>}
        {course && <Check name="isRetired" on={d.isRetired}>{t('lms.retired')}</Check>}
      </div>
      <details className="wide" open={!!d.needs?.length}><summary>{t('lms.needsFirst')}</summary>{setup.courses.filter((c) => c.id !== course?.id && (!c.isRetired || d.needs?.includes(c.id))).map((c) => <Check key={c.id} name="needs" value={c.id} on={d.needs?.includes(c.id)}>{c.title}</Check>)}</details>
      <details className="wide" open={!!d.skills?.length}><summary>{t('lms.teaches')}</summary><p className="hint">{t('lms.teachesNote')}</p>{setup.skills.map((s) => <Check key={s.id} name="skills" value={s.id} on={d.skills?.includes(s.id)}>{s.name}</Check>)}</details>
    </FormDialog>
  );
}

export function CoursePage() {
  const { id } = useParams();
  const { t, date } = useI18n();
  const length = useLength();
  const more = useMoreFacts();
  const navigate = useNavigate();
  const [editing, setEditing] = useState<{ about?: string }>();
  const [giving, setGiving] = useState(false);
  const setup = useApi<TrainingSetup>('/training/setup');
  const course = useApi<CourseDetail>(`/training/courses/${id}`);
  const next = useSend(() => api.post<{ id: string }>(`/training/courses/${id}/versions`, {}), (r) => navigate(`/training-admin/versions/${r.id}`));
  const draft = useSend((version: string) => api.post<{ about: string; points: string[] }>(`/training/versions/${version}/summary`, {}), (r) => setEditing({ about: [r.about, ...r.points.map((p) => `• ${p}`)].join('\n') }));
  return (
    <Loaded query={setup}>{(s) => <Loaded query={course}>{(c) => {
      const published = c.versions.some((v) => v.state === 'Published');
      return (
        <Page title={c.title} note={`${c.code} · ${c.data.category} · ${length(c.data.minutes)}`} actions={<><Link to="/training-admin">{t('lms.back')}</Link><button onClick={() => setEditing({})}>{t('edit')}</button>{published && !c.data.isRetired && <button className="primary" onClick={() => setGiving(true)}>{t('lms.give')}</button>}</>}>
          <Card>
            {c.data.about && <p className="long bar-above">{c.data.about}</p>}
            <Facts items={[
              [t('lms.mandatoryNote'), t(c.data.isMandatory ? 'yes' : 'no')], [t('lms.inCatalogue'), t(c.data.isOpen ? 'yes' : 'no')], [t('lms.certificate'), t(c.data.givesCertificate ? 'yes' : 'no')], [t('lms.repeatAfter'), c.data.validMonths && t('lms.monthsN', { n: c.data.validMonths })],
              [t('lms.owner'), c.owner], ...more('courseMore', c.data), [t('lms.needsFirst'), c.data.needs.map((x) => s.courses.find((y) => y.id === x)?.title).join(', ')], [t('lms.teaches'), c.data.skills.map((x) => s.skills.find((y) => y.id === x)?.name).join(', ')],
            ]} />
            <ErrorNote error={draft.error} />
            {s.canDraft && c.versions.some((v) => v.items > 0) && <div className="actions end"><button disabled={draft.isPending} onClick={() => draft.mutate(c.versions.find((v) => v.items > 0)!.id)}>{t(draft.isPending ? 'thinking' : 'lms.draftAbout')}</button></div>}
          </Card>
          <Card title={t('lms.content')} actions={c.versions[0]?.state !== 'Draft' && c.versions[0]?.state !== 'Submitted' && <button disabled={next.isPending} onClick={() => next.mutate(undefined)}>{t(c.versions.length ? 'lms.newVersion' : 'lms.addContent')}</button>}>
            <ErrorNote error={next.error} />
            {c.versions.length === 0 && <p className="empty">{t('lms.noContent')}</p>}
            <ul className="requests">
              {c.versions.map((v) => (
                <li key={v.id}><Link to={`/training-admin/versions/${v.id}`}>{t('version', { n: v.number })}</Link><span>{t('lms.itemsN', { n: v.items })} · {t('lms.from', { date: date(v.effectiveFrom) })}{v.mustRepeat && ` · ${t('lms.mustRepeatShort')}`}{v.note && ` · ${v.note}`}</span>
                  <VersionStatus state={v.state} status={v.requestStatus} isInForce={v.isInForce && v === c.versions.find((x) => x.isInForce)} /></li>
              ))}
            </ul>
          </Card>
          <Classes courseId={c.id} canAdd={published && !c.data.isRetired} />
          <Card title={t('lms.exams')} actions={<Link className="button" to={`/exams?new=${c.id}`}>{t('lms.newExam')}</Link>}>
            {c.exams.length === 0 ? <p className="empty">{t('lms.noExamYet')}</p> : (
              <ul className="requests">{c.exams.map((x) => <li key={x.id}><Link to={`/exams/${x.id}`}>{x.title}</Link><span>{x.code}{x.isRequired && ` · ${t('lms.requiredExam')}`}</span>{x.isRetired && <span className="status">{t('Closed')}</span>}</li>)}</ul>
            )}
          </Card>
          <Link to={`/training-admin?tab=people&course=${c.id}`}>{t('lms.whoLearns')}</Link>
          {editing && <CourseDialog key={editing.about} setup={s} course={c} about={editing.about} onClose={() => setEditing(undefined)} />}
          {giving && <RuleDialog setup={s} courseId={c.id} onClose={() => setGiving(false)} />}
        </Page>
      );
    }}</Loaded>}</Loaded>
  );
}

export function VersionStatus({ state, status, isInForce = false }: { state: ContentVersion['state']; status: ContentVersion['requestStatus']; isInForce?: boolean }) {
  const { t } = useI18n();
  if (state === 'Published') return <span className={`status ${isInForce ? 'good' : ''}`}>{t(isInForce ? 'lms.inForce' : 'lms.published')}</span>;
  return <Status value={state === 'Draft' ? 'Draft' : status === 'Returned' || status === 'Rejected' ? status : 'Submitted'} />;
}

export function VersionPage() {
  const { id } = useParams();
  const version = useApi<ContentVersion>(`/training/versions/${id}`);
  return <Loaded query={version}>{(v) => <VersionEditor key={v.id + v.state + v.requestStatus} version={v} />}</Loaded>;
}

const fileTypes = '.pdf,.docx,.xlsx,.pptx,.txt,.md,.png,.jpg,.jpeg,.webp,.mp4,.m4v,.webm,.mp3,.m4a,.doc,.xls,.ppt';

/** How long a video or a sound is, as this browser reads it. */
const lengthOf = (file: File) => new Promise<number>((done) => {
  if (!/^(video|audio)\//.test(file.type)) return done(0);
  const player = document.createElement(file.type.startsWith('video/') ? 'video' : 'audio');
  const url = URL.createObjectURL(file);
  const end = (seconds: number) => { URL.revokeObjectURL(url); done(Number.isFinite(seconds) ? Math.floor(seconds) : 0); };
  player.onloadedmetadata = () => end(player.duration);
  player.onerror = () => end(0);
  player.src = url;
});

/** A question between the parts: what is asked, the answers, and which of them are right. */
function QuestionFields({ item: i, onChange }: { item: ContentItem; onChange: (part: Partial<ContentItem>) => void }) {
  const { t, n } = useI18n();
  const [options, right] = [i.options ?? [], i.right ?? []];
  return (
    <div className="wide">
      <Field label={t('lms.question')}><textarea rows={2} maxLength={2000} value={i.text ?? ''} onChange={(e) => onChange({ text: e.target.value })} /></Field>
      <p className="hint">{t('lms.rightNote')}</p>
      {options.map((o, x) => (
        <div key={x} className="option">
          <input type="checkbox" aria-label={t('lms.isRight')} checked={right.includes(x)} onChange={(e) => onChange({ right: e.target.checked ? [...right, x] : right.filter((r) => r !== x) })} />
          <input aria-label={`${t('lms.option')} ${n(x + 1)}`} maxLength={500} value={o} onChange={(e) => onChange({ options: options.map((y, z) => (z === x ? e.target.value : y)) })} />
          {options.length > 2 && <button type="button" className="link" onClick={() => onChange({ options: options.filter((_, z) => z !== x), right: right.filter((r) => r !== x).map((r) => (r > x ? r - 1 : r)) })}>{t('remove')}</button>}
        </div>
      ))}
      {options.length < 10 && <button type="button" className="link" onClick={() => onChange({ options: [...options, ''] })}>{t('lms.addOption')}</button>}
      <Field label={t('lms.why')}><input maxLength={2000} value={i.why ?? ''} onChange={(e) => onChange({ why: e.target.value })} /></Field>
    </div>
  );
}

function VersionEditor({ version: v }: { version: ContentVersion }) {
  const { t, n, date } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const [sections, setSections] = useState<ContentSection[]>(v.sections.length > 0 ? v.sections : [{ id: newId(), title: t('lms.partN', { n: 1 }), items: [] }]);
  const [files, setFiles] = useState<TrainingFile[]>(v.files);
  const [from, setFrom] = useState(v.canEdit && v.effectiveFrom < today() ? today() : v.effectiveFrom);
  const [mustRepeat, setMustRepeat] = useState(v.mustRepeat);
  const [note, setNote] = useState(v.note ?? '');
  const [viewing, setViewing] = useState<ContentItem>();
  const body = () => ({ sections, effectiveFrom: from, mustRepeat, note: note || null });
  const save = useSend(() => api.put(`/training/versions/${v.id}`, body()), () => message(t('saved')));
  const send = useSend(() => api.post(`/training/versions/${v.id}/submit`, body()), () => { message(t('lms.sent')); navigate(`/training-admin/courses/${v.courseId}`); });
  const drop = useSend(() => api.remove(`/training/versions/${v.id}`), () => navigate(`/training-admin/courses/${v.courseId}`));
  const upload = useSend(async ({ file, section }: { file: File; section: string }) => {
    const form = new FormData();
    form.append('file', file);
    const [stored, seconds] = await Promise.all([api.post<TrainingFile>('/training/files', form), lengthOf(file)]);
    return { stored, seconds, section };
  }, ({ stored, seconds, section }) => {
    setFiles((x) => [...x, stored]);
    add(section, { title: stored.name.replace(/\.\w+$/, ''), kind: 'File', fileId: stored.id, seconds });
  });
  const uploadPackage = useSend(({ file, section }: { file: File; section: string }) => {
    const form = new FormData();
    form.append('file', file);
    return api.post<TrainingFile>('/training/packages', form).then((stored) => ({ stored, section }));
  }, ({ stored, section }) => {
    setFiles((x) => [...x, stored]);
    add(section, { title: stored.name.replace(/\.\w+$/, ''), kind: 'Package', fileId: stored.id });
  });
  const add = (section: string, part: Partial<ContentItem>) => setSections((all) => all.map((s) => (s.id === section ? { ...s, items: [...s.items, { id: newId(), title: '', kind: 'Text', fileId: null, url: null, text: null, seconds: 0, isRequired: true, ...part }] } : s)));
  const setSection = (id: string, part: Partial<ContentSection>) => setSections(sections.map((s) => (s.id === id ? { ...s, ...part } : s)));
  const setItem = (section: ContentSection, id: string, part: Partial<ContentItem>) => setSection(section.id, { items: section.items.map((i) => (i.id === id ? { ...i, ...part } : i)) });
  const move = <T,>(list: T[], index: number, by: number) => { const copy = [...list]; [copy[index], copy[index + by]] = [copy[index + by], copy[index]]; return copy; };
  const busy = save.isPending || send.isPending || upload.isPending || uploadPackage.isPending;
  const media = (i: ContentItem) => /^(video|audio)\//.test(files.find((f) => f.id === i.fileId)?.contentType ?? '');
  return (
    <Page title={`${v.course}: ${t('version', { n: v.number })}`} note={<VersionStatus state={v.state} status={v.requestStatus} isInForce={v.state === 'Published'} />}
      actions={<>{v.requestId && <Link to={`/approvals/${v.requestId}`}>{t('lms.toRequest')}</Link>}{v.canEdit && <Link to={`/training-admin/courses/${v.courseId}`}>{t('lms.back')}</Link>}</>}>
      {!v.canEdit && <Card><Facts items={[[t('lms.effectiveFrom'), date(v.effectiveFrom)], [t('lms.whatIsNew'), v.note], [t('lms.mustRepeat'), t(v.mustRepeat ? 'yes' : 'no')]]} /></Card>}
      {sections.map((s, at) => (
        <Card key={s.id}>
          <div className="card-head">
            {v.canEdit ? <Field label={t('lms.part')}><input value={s.title} maxLength={200} onChange={(e) => setSection(s.id, { title: e.target.value })} /></Field> : <h2>{s.title}</h2>}
            {v.canEdit && <div className="actions">{at > 0 && <button className="link" onClick={() => setSections(move(sections, at, -1))}>{t('lms.up')}</button>}{sections.length > 1 && <button className="link" onClick={() => setSections(sections.filter((x) => x !== s))}>{t('remove')}</button>}</div>}
          </div>
          {s.items.length === 0 && <p className="hint">{t('lms.emptyPart')}</p>}
          {s.items.map((i, k) => v.canEdit ? (
            <div key={i.id} className="line">
              <div className="form">
                <Field label={`${n(k + 1)}. ${t(`lms.kind.${i.kind}`)}`}><input aria-label={t('lms.itemTitle')} maxLength={200} value={i.title} onChange={(e) => setItem(s, i.id, { title: e.target.value })} /></Field>
                <Field label={t(media(i) ? 'lms.lengthSeconds' : 'lms.leastSeconds')}><input type="number" min={0} max={86400} value={i.seconds} onChange={(e) => setItem(s, i.id, { seconds: Number(e.target.value) })} /></Field>
                <label className="check"><input type="checkbox" checked={i.isRequired} onChange={(e) => setItem(s, i.id, { isRequired: e.target.checked })} />{t('lms.mustDo')}</label>
                {i.kind === 'Link' && <div className="wide"><Field label={t('lms.address')}><input type="url" maxLength={2000} placeholder="https://" value={i.url ?? ''} onChange={(e) => setItem(s, i.id, { url: e.target.value })} /></Field></div>}
                {i.kind === 'Text' && <div className="wide"><Field label={t('lms.text')}><textarea rows={6} maxLength={50000} value={i.text ?? ''} onChange={(e) => setItem(s, i.id, { text: e.target.value })} /></Field></div>}
                {i.kind === 'Question' && <QuestionFields item={i} onChange={(part) => setItem(s, i.id, part)} />}
              </div>
              <div className="actions"><small>{files.find((f) => f.id === i.fileId)?.name}</small>{(i.kind === 'File' || i.kind === 'Package') && <button className="link" onClick={() => setViewing(i)}>{t('lms.view')}</button>}{k > 0 && <button className="link" onClick={() => setSection(s.id, { items: move(s.items, k, -1) })}>{t('lms.up')}</button>}<button className="link" onClick={() => setSection(s.id, { items: s.items.filter((x) => x !== i) })}>{t('remove')}</button></div>
            </div>
          ) : (
            <details key={i.id} className="line"><summary><b>{n(k + 1)}. {i.title}</b>{!i.isRequired && ` · ${t('lms.optional')}`}</summary>{i.kind === 'Text' ? <p className="long">{i.text}</p> : i.kind === 'Question' ? <><p>{i.text}</p><ul>{i.options!.map((o, x) => <li key={x}>{i.right!.includes(x) ? '✓ ' : ''}{o}</li>)}</ul>{i.why && <p className="hint">{i.why}</p>}</> : i.kind === 'Package' ? <PackageView path={`/training/packages/${i.fileId}`} /> : i.kind === 'Link' ? <a href={i.url!} target="_blank" rel="noopener noreferrer">{i.url}</a> : <FileView file={files.find((f) => f.id === i.fileId)!} />}</details>
          ))}
          {v.canEdit && (
            <div className="actions">
              <label className="button">{t(upload.isPending && upload.variables?.section === s.id ? 'lms.uploading' : 'lms.addFile')}<input type="file" hidden accept={fileTypes} disabled={busy} onChange={(e) => { const file = e.target.files?.[0]; e.target.value = ''; if (file) upload.mutate({ file, section: s.id }); }} /></label>
              <button onClick={() => add(s.id, { kind: 'Text' })}>{t('lms.addText')}</button><button onClick={() => add(s.id, { kind: 'Link' })}>{t('lms.addLink')}</button>
              <button onClick={() => add(s.id, { kind: 'Question', options: ['', ''], right: [0], why: '' })}>{t('lms.addQuestionHere')}</button>
              <label className="button">{t(uploadPackage.isPending && uploadPackage.variables?.section === s.id ? 'lms.uploading' : 'lms.addPackage')}<input type="file" hidden accept=".zip" disabled={busy} onChange={(e) => { const file = e.target.files?.[0]; e.target.value = ''; if (file) uploadPackage.mutate({ file, section: s.id }); }} /></label>
            </div>
          )}
        </Card>
      ))}
      {v.canEdit && (
        <>
          <p className="bar-above"><button onClick={() => setSections([...sections, { id: newId(), title: t('lms.partN', { n: sections.length + 1 }), items: [] }])}>{t('lms.addPart')}</button></p>
          <ErrorNote error={upload.error ?? uploadPackage.error} />
          <p className="hint">{t('lms.filesNote')}</p>
          <Card title={t('lms.publish')}>
            <div className="form">
              <Field label={t('lms.effectiveFrom')}><input type="date" min={today()} required value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
              <Field label={t('lms.whatIsNew')}><input maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} /></Field>
              {v.number > 1 && <label className="check wide"><input type="checkbox" checked={mustRepeat} onChange={(e) => setMustRepeat(e.target.checked)} />{t('lms.mustRepeatNote')}</label>}
            </div>
            <ErrorNote error={save.error ?? send.error ?? drop.error} />
            <div className="actions end"><button className="danger" disabled={busy || drop.isPending} onClick={() => drop.mutate(undefined)}>{t('lms.dropVersion')}</button><button disabled={busy} onClick={() => save.mutate(undefined)}>{t('saveDraft')}</button><button className="primary" disabled={busy} onClick={() => send.mutate(undefined)}>{t('sendForApproval')}</button></div>
          </Card>
        </>
      )}
      {viewing && <FormDialog title={viewing.title} onClose={() => setViewing(undefined)} error={null} busy={false} onSubmit={() => {}}><div className="wide">{viewing.kind === 'Package' ? <PackageView path={`/training/packages/${viewing.fileId}`} /> : <FileView file={files.find((f) => f.id === viewing.fileId)!} />}</div></FormDialog>}
    </Page>
  );
}

function Paths({ setup }: { setup: TrainingSetup }) {
  const { t, language } = useI18n();
  const [editing, setEditing] = useState<LearningPath | 'new'>();
  const list = useApi<LearningPath[]>('/training/paths');
  const title = (id: string) => setup.courses.find((c) => c.id === id)?.title ?? '–';
  return (
    <Card title={t('lms.tab.paths')} actions={<button onClick={() => setEditing('new')}>{t('lms.newPath')}</button>}>
      <p className="hint">{t('lms.pathsNote')}</p>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('lms.noPaths')}</p> : (
        <ul className="requests">{all.map((p) => <li key={p.id}><b>{(language === 'bn' && p.data.titleBn) || p.data.title}</b><span>{p.data.courseIds.map(title).join(p.data.inOrder ? ', ' : ' · ')}{p.data.inOrder && ` (${t('lms.inOrder')})`}</span>{p.data.isRetired && <span className="status">{t('Closed')}</span>}<button className="link last" onClick={() => setEditing(p)}>{t('edit')}</button></li>)}</ul>
      )}</Loaded>
      {editing && <PathDialog setup={setup} path={editing === 'new' ? undefined : editing} onClose={() => setEditing(undefined)} />}
    </Card>
  );
}

function PathDialog({ setup, path, onClose }: { setup: TrainingSetup; path?: LearningPath; onClose: () => void }) {
  const { t, n } = useI18n();
  const [ids, setIds] = useState(path?.data.courseIds ?? []);
  const save = useSave((form) => {
    const body = { title: form.get('title'), titleBn: form.get('titleBn') || null, about: form.get('about') || null, courseIds: ids, inOrder: form.has('inOrder'), isRetired: form.has('isRetired') };
    return path ? api.put(`/training/paths/${path.id}`, body) : api.post('/training/paths', body);
  }, onClose);
  return (
    <FormDialog title={t(path ? 'lms.path' : 'lms.newPath')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('nameEn')}><input name="title" required maxLength={200} defaultValue={path?.data.title} /></Field>
      <Field label={t('nameBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={path?.data.titleBn ?? ''} /></Field>
      <div className="wide"><Field label={t('lms.about')}><input name="about" maxLength={2000} defaultValue={path?.data.about ?? ''} /></Field></div>
      <div className="wide">
        <ol className="requests">{ids.map((id, i) => <li key={id}>{n(i + 1)}. {setup.courses.find((c) => c.id === id)?.title}<span className="actions last">{i > 0 && <button type="button" className="link" onClick={() => setIds(ids.map((x, k) => (k === i - 1 ? id : k === i ? ids[i - 1] : x)))}>{t('lms.up')}</button>}<button type="button" className="link" onClick={() => setIds(ids.filter((x) => x !== id))}>{t('remove')}</button></span></li>)}</ol>
        <Field label={t('lms.addCourse')}><select value="" onChange={(e) => setIds([...ids, e.target.value])}><option value="">{t('choose')}</option>{setup.courses.filter((c) => !c.isRetired && !ids.includes(c.id)).map((c) => <option key={c.id} value={c.id}>{c.title}</option>)}</select></Field>
      </div>
      <Check name="inOrder" on={path?.data.inOrder ?? true}>{t('lms.inOrderNote')}</Check>
      {path && <Check name="isRetired" on={path.data.isRetired}>{t('lms.retiredPath')}</Check>}
    </FormDialog>
  );
}

function Rules({ setup }: { setup: TrainingSetup }) {
  const { t, n, date } = useI18n();
  const message = useMessage();
  const [params, setParams] = useSearchParams();
  const audience = useAudienceText();
  // The assistant opens this page with the form filled in.
  const prepared = params.get('course') ? { courseId: params.get('course')!, unitId: params.get('unit'), days: params.get('days') } : undefined;
  const { state } = useLocation() as { state: { people?: { id: string }[] } | null };
  const [adding, setAdding] = useState(!!prepared || !!state?.people);
  const [ending, setEnding] = useState<TrainingRule>();
  const list = useApi<TrainingRule[]>('/training/assignments');
  const end = useSend(({ id, takeBack }: { id: string; takeBack: boolean }) => api.post(`/training/assignments/${id}/end`, { takeBack }), () => { message(t('saved')); setEnding(undefined); });
  return (
    <Card title={t('lms.tab.assignments')} actions={<button className="primary" onClick={() => setAdding(true)}>{t('lms.give')}</button>}>
      <p className="hint">{t('lms.rulesNote')}</p>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('lms.noRules')}</p> : (
        <div className="scroll">
          <table>
            <thead><tr><th>{t('lms.course')}</th><th>{t('lms.who')}</th><th>{t('lms.lastDay')}</th><th className="num">{t('lms.openN')}</th><th className="num">{t('lms.finished')}</th><th /></tr></thead>
            <tbody>{all.map((r) => (
              <tr key={r.id}>
                <td><b>{r.title}</b>{r.isPath && ` (${t('lms.path')})`}<br /><small>{r.byName} · {date(r.from)}</small></td><td>{audience(r, r.who, r.morePeople)}</td><td>{r.dueOn ? date(r.dueOn) : r.dueDays ? t('lms.afterDays', { n: r.dueDays }) : t('lms.noLastDay')}</td><td className="num">{n(r.open)}</td><td className="num">{n(r.done)}</td>
                <td className="row-actions">{r.isEnded ? <span className="status">{t('lms.ended')}</span> : <button className="link" onClick={() => setEnding(r)}>{t('lms.end')}</button>}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}</Loaded>
      {adding && <RuleDialog setup={setup} people={state?.people?.map((p) => p.id)} courseId={prepared?.courseId} unitId={prepared?.unitId} days={prepared?.days} onClose={() => { setAdding(false); setParams({ tab: 'assignments' }, { replace: true }); }} />}
      {ending && (
        <FormDialog title={`${t('lms.end')}: ${ending.title}`} submit={t('lms.end')} onClose={() => setEnding(undefined)} error={end.error} busy={end.isPending} onSubmit={(form) => end.mutate({ id: ending.id, takeBack: form.has('takeBack') })}>
          <p className="wide">{t('lms.endNote')}</p><Check name="takeBack">{t('lms.takeBack')}</Check>
        </FormDialog>
      )}
    </Card>
  );
}

function RuleDialog({ setup, people, courseId, unitId, days, onClose }: { setup: TrainingSetup; people?: string[]; courseId?: string; unitId?: string | null; days?: string | null; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const paths = useApi<LearningPath[]>('/training/paths');
  const [what, setWhat] = useState(courseId ? `c${courseId}` : '');
  const [who, setWho] = useState(people ? { ...nobody, employmentIds: people } : unitId ? { ...nobody, unitIds: [unitId] } : nobody);
  const [due, setDue] = useState<'days' | 'date' | 'none'>('days');
  const save = useSend((form: FormData) => api.post<{ people: number }>('/training/assignments', {
    courseId: what.startsWith('c') ? what.slice(1) : null, pathId: what.startsWith('p') ? what.slice(1) : null, audience: who, dueOn: due === 'date' ? form.get('dueOn') : null, dueDays: due === 'days' ? Number(form.get('dueDays')) : null,
  }), ({ people }) => { message(t('lms.given', { n: people })); onClose(); });
  return (
    <FormDialog title={t('lms.give')} submit={t('lms.give')} onClose={onClose} error={save.error} busy={save.isPending || !what || !isSomebody(who)} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('lms.course')}><select required value={what} onChange={(e) => setWhat(e.target.value)}><option value="">{t('choose')}</option>
        <optgroup label={t('lms.tab.courses')}>{setup.courses.filter((c) => !c.isRetired).map((c) => <option key={c.id} value={`c${c.id}`}>{c.title}</option>)}</optgroup>
        {!!paths.data?.length && <optgroup label={t('lms.tab.paths')}>{paths.data.filter((p) => !p.data.isRetired).map((p) => <option key={p.id} value={`p${p.id}`}>{p.data.title}</option>)}</optgroup>}
      </select></Field>
      <Field label={t('lms.lastDay')}><select value={due} onChange={(e) => setDue(e.target.value as typeof due)}><option value="days">{t('lms.dueDays')}</option><option value="date">{t('lms.dueDate')}</option><option value="none">{t('lms.noLastDay')}</option></select></Field>
      {due === 'days' && <Field label={t('days')}><input name="dueDays" type="number" min={1} max={1000} required defaultValue={days ?? 30} /></Field>}
      {due === 'date' && <Field label={t('date')}><input name="dueOn" type="date" min={today()} required /></Field>}
      <AudienceForm value={who} onChange={setWho} setup={setup} />
      <p className="wide hint">{t('lms.ruleNote')}</p>
    </FormDialog>
  );
}

function Certificates() {
  const { t, n, date } = useI18n();
  const message = useMessage();
  const [search, setSearch] = useState('');
  const [state, setState] = useState('');
  const [page, setPage] = useState(1);
  const [revoking, setRevoking] = useState<string>();
  const list = useApi<CertificateList>(`/training/certificates?page=${page}&search=${encodeURIComponent(useDelayed(search))}${state && `&state=${state}`}`);
  const release = useSend((id: string) => api.post(`/training/certificates/${id}/release`, {}), () => message(t('saved')));
  const revoke = useSave((form) => api.post(`/training/certificates/${revoking}/revoke`, { reason: form.get('reason') }), () => setRevoking(undefined));
  return (
    <Card title={t('lms.tab.certificates')}>
      <div className="filters">
        <Field label={t('lms.searchCertificate')}><input type="search" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} /></Field>
        <Field label={t('state')}><select value={state} onChange={(e) => { setState(e.target.value); setPage(1); }}><option value="">{t('all')}</option>{(['Waiting', 'Valid', 'Revoked'] as const).map((s) => <option key={s} value={s}>{t(`lms.certificate.${s}`)}</option>)}</select></Field>
      </div>
      {!!list.data?.waiting && <p className="notice">{t('lms.certificatesWait', { n: list.data.waiting })}</p>}
      <ErrorNote error={release.error} />
      <Loaded query={list}>{(p) => p.items.length === 0 ? <p className="empty">{t('lms.noCertificates')}</p> : (
        <>
          <div className="scroll">
            <table>
              <thead><tr><th>{t('employee')}</th><th>{t('lms.course')}</th><th className="num">{t('lms.percent')}</th><th>{t('lms.paper.date')}</th><th>{t('lms.validUntil')}</th><th>{t('state')}</th><th /></tr></thead>
              <tbody>{p.items.map((c) => (
                <tr key={c.id}><td><Link to={`/training/certificates/${c.id}`}><b>{c.holder}</b></Link><br /><small>{c.number}</small></td><td>{c.title}</td><td className="num">{c.percent === null ? '–' : n(c.percent)}</td><td>{date(c.issuedOn)}</td><td>{c.validUntil ? date(c.validUntil) : '–'}</td>
                  <td><CertificateStatus value={c.state} />{c.reason && <><br /><small>{c.reason}</small></>}</td>
                  <td className="row-actions">{c.state === 'Waiting' && !c.isMine && <button className="link" disabled={release.isPending} onClick={() => release.mutate(c.id)}>{t('lms.release')}</button>}{c.state !== 'Revoked' && !c.isMine && <button className="link" onClick={() => setRevoking(c.id)}>{t('lms.revoke')}</button>}</td></tr>
              ))}</tbody>
            </table>
          </div>
          <Pager total={p.total} size={p.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {revoking && (
        <FormDialog title={t('lms.revoke')} submit={t('lms.revoke')} onClose={() => setRevoking(undefined)} error={revoke.error} busy={revoke.isPending} onSubmit={(form) => revoke.mutate(form)}>
          <p className="wide">{t('lms.revokeNote')}</p><div className="wide"><Field label={t('reason')}><input name="reason" required maxLength={200} /></Field></div>
        </FormDialog>
      )}
    </Card>
  );
}

function Report() {
  const { t, n } = useI18n();
  const report = useApi<TrainingReport>('/training/report');
  const share = (done: number, given: number) => (given === 0 ? 0 : Math.round((100 * done) / given));
  return (
    <Loaded query={report}>{(r) => (
      <>
        <div className="kpis">
          {([['lms.kpi.open', n(r.open)], ['lms.kpi.late', n(r.late)], ['lms.kpi.done', n(r.done)], ['lms.kpi.hours', n(r.hours)], ['lms.kpi.pass', r.passPercent === null ? '–' : t('percent', { n: r.passPercent })], ['lms.kpi.certificates', n(r.certificates)]] as const).map(([key, value]) => <section key={key} className="card"><span>{t(key)}</span><strong>{value}</strong></section>)}
        </div>
        <Card title={t('lms.byCourse')}>
          {r.courses.length === 0 ? <p className="empty">{t('lms.nobodyHere')}</p> : (
            <div className="scroll"><table>
              <thead><tr><th>{t('lms.course')}</th><th>{t('lms.finished')}</th><th className="num">{t('lms.standing.Late')}</th><th className="num">{t('hours')}</th><th className="num">{t('lms.kpi.pass')}</th><th>{t('lms.opinions')}</th><th>{t('lms.effect')}</th></tr></thead>
              <tbody>{r.courses.map((c) => (
                <tr key={c.id}><td><Link to={`/training-admin?tab=people&course=${c.id}`}>{c.title}</Link></td><td><Bar percent={share(c.done, c.given)} text={`${n(c.done)} / ${n(c.given)}`} /></td><td className="num">{c.late > 0 ? <span className="status bad">{n(c.late)}</span> : '–'}</td><td className="num">{n(c.hours)}</td>
                  <td className="num">{c.passPercent === null ? '–' : t('percent', { n: c.passPercent })}</td><td>{c.stars === null ? '–' : <><Stars value={c.stars} /> {n(c.stars)}</>}</td><td>{c.effect === null ? '–' : <><Stars value={c.effect} /> {n(c.effect)}</>}</td></tr>
              ))}</tbody>
            </table></div>
          )}
        </Card>
        {r.departments.length > 0 && (
          <Card title={t('lms.byUnit')}>
            <p className="hint">{t('lms.byUnitNote')}</p>
            <div className="scroll"><table>
              <thead><tr><th>{t('department')}</th><th>{t('lms.finished')}</th><th className="num">{t('lms.standing.Late')}</th></tr></thead>
              <tbody>{r.departments.map((d) => <tr key={d.department}><td>{d.department}</td><td><Bar percent={share(d.done, d.given)} text={`${n(d.done)} / ${n(d.given)}`} /></td><td className="num">{d.late > 0 ? <span className="status bad">{n(d.late)}</span> : '–'}</td></tr>)}</tbody>
            </table></div>
          </Card>
        )}
      </>
    )}</Loaded>
  );
}

function Bar({ percent, text }: { percent: number; text: string }) {
  return <span className="progress"><i><i style={{ inlineSize: `${percent}%` }} /></i>{text}</span>;
}

function Settings({ setup: { settings } }: { setup: TrainingSetup }) {
  const { t } = useI18n();
  const [grades, setGrades] = useState(settings.grades);
  const text = (form: FormData, key: string) => (form.get(key) as string) || null;
  const save = useSave((form) => api.put('/training/settings', {
    heading: form.get('heading'), headingBn: text(form, 'headingBn'), signer: form.get('signer'), signerTitle: form.get('signerTitle'), secondSigner: text(form, 'secondSigner'), secondSignerTitle: text(form, 'secondSignerTitle'),
    publicAddress: text(form, 'publicAddress'), remindDays: Number(form.get('remindDays')), renewDays: Number(form.get('renewDays')), grades,
  }));
  const set = (index: number, part: object) => setGrades(grades.map((g, i) => (i === index ? { ...g, ...part } : g)));
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      <Card title={t('lms.certificate')}>
        <div className="form">
          <Field label={t('lms.headingEn')}><input name="heading" required maxLength={200} defaultValue={settings.heading} /></Field><Field label={t('lms.headingBn')}><input name="headingBn" lang="bn" maxLength={200} defaultValue={settings.headingBn ?? ''} /></Field>
          <Field label={t('lms.signer')}><input name="signer" required maxLength={200} defaultValue={settings.signer} /></Field><Field label={t('lms.signerTitle')}><input name="signerTitle" required maxLength={200} defaultValue={settings.signerTitle} /></Field>
          <Field label={t('lms.secondSigner')}><input name="secondSigner" maxLength={200} defaultValue={settings.secondSigner ?? ''} /></Field><Field label={t('lms.secondSignerTitle')}><input name="secondSignerTitle" maxLength={200} defaultValue={settings.secondSignerTitle ?? ''} /></Field>
          <div className="wide"><Field label={t('lms.publicAddress')}><input name="publicAddress" type="url" maxLength={200} placeholder="https://hr.example.com" defaultValue={settings.publicAddress ?? ''} /></Field><p className="hint">{t('lms.publicAddressNote')}</p></div>
        </div>
      </Card>
      <Card title={t('lms.gradesTitle')} actions={<button type="button" onClick={() => setGrades([...grades, { from: 0, name: '', nameBn: null }])}>{t('lms.addGrade')}</button>}>
        {grades.map((g, i) => (
          <div key={i} className="contact"><input aria-label={t('lms.fromPercent')} type="number" min={0} max={100} required value={g.from} onChange={(e) => set(i, { from: Number(e.target.value) })} /><input aria-label={t('nameEn')} required maxLength={100} value={g.name} onChange={(e) => set(i, { name: e.target.value })} /><input aria-label={t('nameBn')} lang="bn" maxLength={100} value={g.nameBn ?? ''} onChange={(e) => set(i, { nameBn: e.target.value || null })} /><button type="button" className="link" onClick={() => setGrades(grades.filter((_, k) => k !== i))}>{t('remove')}</button></div>
        ))}
      </Card>
      <Card title={t('lms.reminders')}>
        <div className="form"><Field label={t('lms.remindDays')}><input name="remindDays" type="number" min={1} max={60} required defaultValue={settings.remindDays} /></Field><Field label={t('lms.renewDays')}><input name="renewDays" type="number" min={1} max={180} required defaultValue={settings.renewDays} /></Field></div>
        <ErrorNote error={save.error} />
        <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>
      </Card>
    </form>
  );
}
