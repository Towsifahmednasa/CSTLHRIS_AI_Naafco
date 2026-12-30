import type { ReactNode } from 'react';
import { useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type Article, type ArticleList, type FoundHelp, type HelpCategory, type Helpdesk as Desk, type HelpNumbers, type HelpReply, type HelpReport, type HelpSettings, type Me, type QueueView, type TicketDetail, type TicketPriority, type TicketQueue, type TicketState } from '../api';
import { useI18n } from '../i18n';
import { MoreFolded, readMore, useMoreFacts } from '../more';
import { Attach, Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Tabs, addDays, today, useDelayed, useMessage, useSave, useSend, type Choice } from '../ui';
import { Stars, StarsDialog } from './Training';

const tones: Record<TicketState, string> = { New: 'wait', Working: 'info', Waiting: 'wait', Solved: 'good', Closed: '' };
const priorities: TicketPriority[] = ['Low', 'Normal', 'High', 'Urgent'];
const views: QueueView[] = ['Open', 'Mine', 'Free', 'Late', 'Waiting', 'Solved', 'All'];
const tabs = ['mine', 'articles', 'queue', 'replies', 'report', 'setup'] as const;

function State({ value }: { value: TicketState }) {
  const { t } = useI18n();
  return <span className={`status ${tones[value]}`}>{t(`help.state.${value}`)}</span>;
}

const Urgency = ({ value }: { value: TicketPriority }) => {
  const { t } = useI18n();
  return value === 'High' || value === 'Urgent' ? <span className="status bad">{t(`help.priority.${value}`)}</span> : null;
};

export function Helpdesk({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const desk = useApi<Desk>('/helpdesk');
  return (
    <Page title={t('help')} note={t('helpNote')}>
      <Loaded query={desk}>{(d) => {
        const shown = tabs.filter((x) => ({ mine: d.canAsk, articles: true, queue: d.hasQueue, replies: d.hasQueue, report: d.seesReport, setup: d.canSet })[x]);
        const tab = shown.find((x) => x === params.get('tab')) ?? shown[0];
        return (
          <>
            <Tabs names={shown.map((x) => [x, t(`help.tab.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
            {tab === 'mine' && <Mine desk={d} />}
            {tab === 'articles' && <Articles desk={d} />}
            {tab === 'queue' && <Queue desk={d} me={me} />}
            {tab === 'replies' && <Replies desk={d} />}
            {tab === 'report' && <Report />}
            {tab === 'setup' && <Setup isHead={me.roles.includes('HrHead')} />}
          </>
        );
      }}</Loaded>
    </Page>
  );
}

function Mine({ desk }: { desk: Desk }) {
  const { t, time } = useI18n();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [asking, setAsking] = useState(params.has('new'));
  return (
    <Card title={t('help.myTickets')} actions={<button className="primary" onClick={() => setAsking(true)}>{t('help.ask')}</button>}>
      <p className="hint">{t('help.askNote')}</p>
      {desk.tickets.length === 0 ? <p className="empty">{t('help.noTickets')}</p> : (
        <ul className="requests bar-above">
          {desk.tickets.map((x) => (
            <li key={x.id}>
              <Link to={`/helpdesk/tickets/${x.id}`}>{x.number}</Link><b>{x.subject}</b><span>{x.category} · {time(x.at)}{x.helperName && ` · ${t('eng.with', { name: x.helperName })}`}</span>
              <State value={x.state} />{x.state === 'Waiting' && <span className="status bad">{t('help.waitsForYou')}</span>}{x.isLate && x.state !== 'Waiting' && <span className="status bad">{t('eng.late')}</span>}{x.rating ? <Stars value={x.rating} /> : null}
            </li>
          ))}
        </ul>
      )}
      {asking && <AskDialog desk={desk} start={params} onClose={() => { setAsking(false); setParams({}, { replace: true }); }} onSent={(id) => navigate(`/helpdesk/tickets/${id}`)} />}
    </Card>
  );
}

/** Looks for an answer while the person writes, so that some tickets need not be sent. */
function AskDialog({ desk, start, forOthers = false, onClose, onSent }: { desk: Desk; start?: URLSearchParams; forOthers?: boolean; onClose: () => void; onSent: (id: string) => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const known = desk.categories.find((c) => c.name.toLowerCase() === start?.get('about')?.toLowerCase() || c.id === start?.get('about'));
  const [subject, setSubject] = useState(start?.get('subject') ?? '');
  const [text, setText] = useState(start?.get('text') ?? '');
  const [category, setCategory] = useState(known?.id ?? '');
  const [priority, setPriority] = useState<TicketPriority>('Normal');
  const [person, setPerson] = useState<Choice | null>(null);
  const [found, setFound] = useState<FoundHelp[]>();
  const about = desk.categories.find((c) => c.id === category);
  const look = useSend(() => api.post<FoundHelp[]>('/helpdesk/find', { subject, text }), setFound);
  const sort = useSend(() => api.post<{ categoryId: string | null; priority: TicketPriority }>('/helpdesk/sort', { subject, text }), (r) => { if (r.categoryId) setCategory(r.categoryId); setPriority(r.priority); });
  const send = useSend((form: FormData) => api.post<{ id: string; number: string }>('/helpdesk/tickets', { categoryId: category, priority, subject, text, forId: person?.id ?? null, more: readMore('helpMore', form, forOthers ? {} : { channel: 'Web' }) }), (r) => { message(t('help.sent', { number: r.number })); onSent(r.id); });
  return (
    <FormDialog title={t('help.ask')} submit={t('send')} onClose={onClose} error={send.error ?? look.error ?? sort.error} busy={send.isPending || (forOthers && !person)} onSubmit={(form) => { if (!forOthers) form.set('helpMore.channel', 'Web'); send.mutate(form); }}>
      {forOthers && <div className="wide"><PersonPicker label={t('help.forWhom')} value={person} onChange={setPerson} /></div>}
      <div className="wide"><Field label={t('help.subject')}><input required maxLength={200} value={subject} onChange={(e) => setSubject(e.target.value)} onBlur={() => subject.trim().length > 3 && !forOthers && look.mutate(undefined)} /></Field></div>
      {found && found.length > 0 && (
        <div className="wide notice">
          <b>{t('help.maybeAnswered')}</b>
          <ul>{found.map((f) => <li key={f.link + f.title}><Link to={f.link} target="_blank">{f.title}</Link><br /><small>{f.text}</small></li>)}</ul>
        </div>
      )}
      <div className="wide"><Field label={t('help.whatIsIt')}><textarea required maxLength={8000} className="big" value={text} onChange={(e) => setText(e.target.value)} /></Field></div>
      <Field label={t('help.about')}><select required value={category} onChange={(e) => setCategory(e.target.value)}><option value="" disabled>{t('choose')}</option>{desk.categories.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field>
      <Field label={t('help.priority')}><select value={priority} onChange={(e) => setPriority(e.target.value as TicketPriority)}>{priorities.map((p) => <option key={p} value={p}>{t(`help.priority.${p}`)}</option>)}</select></Field>
      {desk.hasAssistant && !forOthers && <div className="wide"><button type="button" disabled={!subject.trim() || sort.isPending} onClick={() => sort.mutate(undefined)}>{t(sort.isPending ? 'thinking' : 'help.sort')}</button></div>}
      <MoreFolded form="helpMore" without={forOthers ? undefined : ['channel']} />
      {about && <p className="wide hint">{about.about}{about.about && ' · '}{t('help.usually', { answer: t('help.hours', { n: about.answerHours }), solve: t('help.hours', { n: about.solveHours }) })}</p>}
      {about?.isConfidential && <p className="wide notice">{t('help.confidentialNote')}</p>}
    </FormDialog>
  );
}

export function TicketPage({ me }: { me: Me }) {
  const { id } = useParams();
  const { t } = useI18n();
  const ticket = useApi<TicketDetail>(`/helpdesk/tickets/${id}`);
  return <Loaded query={ticket}>{(x) => <Page title={`${x.number}: ${x.subject}`} note={<>{x.category} {x.isConfidential && <span className="status wait">{t('help.confidential')}</span>}</>} actions={<Link to={`/helpdesk?tab=${x.isRequester ? 'mine' : 'queue'}`}>{t('help.toList')}</Link>}><Ticket ticket={x} me={me} /></Page>}</Loaded>;
}

function Ticket({ ticket: x, me }: { ticket: TicketDetail; me: Me }) {
  const { t, time, language } = useI18n();
  const message = useMessage();
  const more = useMoreFacts();
  const replies = useApi<HelpReply[]>('/helpdesk/replies', !x.isRequester);
  const path = `/helpdesk/tickets/${x.id}`;
  const [text, setText] = useState('');
  const [isNote, setIsNote] = useState(false);
  const [then, setThen] = useState('');
  const [rating, setRating] = useState(false);
  const [movingTo, setMovingTo] = useState<TicketDetail['categories'][number]>();
  const navigate = useNavigate();
  const [sources, setSources] = useState<FoundHelp[]>();
  const isOver = x.state === 'Solved' || x.state === 'Closed';
  const write = useSend(() => api.post(`${path}/messages`, { text: text || null, isNote, then: then || null }), () => { setText(''); setThen(''); setSources(undefined); });
  const attach = useSend((file: File) => { const form = new FormData(); form.append('file', file); form.append('isNote', String(isNote)); return api.post(`${path}/files`, form); });
  const work = useSend((change: Partial<Pick<TicketDetail, 'categoryId' | 'priority' | 'helperUserId'>> & { followUpOn?: string | null; noFollowUp?: boolean }) => api.put(path, change), () => message(t('saved')));
  const away = useSend((categoryId: string) => api.put(path, { categoryId }), () => { message(t('saved')); navigate('/helpdesk?tab=queue'); });
  const end = useSend(() => api.post(`${path}/end`, {}));
  const draft = useSend(() => api.post<{ text: string; from: FoundHelp[] }>(`${path}/draft`, {}), (d) => { setText(d.text); setSources(d.from); setIsNote(false); });
  const step = (text: string) => { const [kind, name] = [text.split(':')[0], text.slice(text.indexOf(':') + 1)]; return t(`help.step.${kind as 'Solved' | 'Reopened' | 'Closed' | 'Raised' | 'Given' | 'Moved'}`, { name }); };
  return (
    <>
      <Card>
        <Facts items={[
          [t('state'), <><State value={x.state} /> <Urgency value={x.priority} /></>],
          ...(x.isRequester ? [] : [[t('help.from'), x.seesEmployee ? <Link to={`/employees/${x.requesterId}`}>{x.requester}</Link> : x.requester] as [string, ReactNode]]),
          ...more('helpMore', { ...x.more, channel: x.more.channel === 'Web' ? null : x.more.channel, reach: x.more.reach === 'One' ? null : x.more.reach }),
          [t('help.sentOn'), <>{time(x.at)}{x.sentByName && ` · ${t('help.sentBy', { name: x.sentByName })}`}</>], [t('help.helper'), x.helperName ?? t('help.nobodyYet')],
          [t('help.answerBy'), <>{x.answeredAt ? t('help.answeredOn', { at: time(x.answeredAt) }) : time(x.answerDue)} {x.isAnswerLate && <span className="status bad">{t('eng.late')}</span>}</>],
          [t('help.solveBy'), <>{x.solvedAt ? t('help.solvedOn', { at: time(x.solvedAt) }) : time(x.solveDue)} {x.isSolveLate && <span className="status bad">{t('eng.late')}</span>}</>],
          ...(x.rating ? [[t('help.rating'), <><Stars value={x.rating} /> {x.ratingNote}</>] as [string, ReactNode]] : []),
        ]} />
        {!x.isRequester && !isOver && (
          <div className="filters gap-above">
            <Field label={t('help.helper')}><select value={x.helperUserId ?? ''} disabled={work.isPending} onChange={(e) => work.mutate({ helperUserId: e.target.value })}><option value="" disabled>{t('help.nobodyYet')}</option>{x.helpers.map((h) => <option key={h.userId} value={h.userId}>{h.name}</option>)}</select></Field>
            <Field label={t('help.about')}><select value={x.categoryId} disabled={work.isPending} onChange={(e) => { const next = x.categories.find((c) => c.id === e.target.value)!; if (next.staysMine) work.mutate({ categoryId: next.id }); else setMovingTo(next); }}>{x.categories.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field>
            <Field label={t('help.priority')}><select value={x.priority} disabled={work.isPending} onChange={(e) => work.mutate({ priority: e.target.value as TicketPriority })}>{priorities.map((p) => <option key={p} value={p}>{t(`help.priority.${p}`)}</option>)}</select></Field>
            <Field label={t('help.followUp')}><input type="date" key={x.more.followUpOn} defaultValue={x.more.followUpOn ?? ''} disabled={work.isPending} onBlur={(e) => (e.target.value || null) !== x.more.followUpOn && work.mutate(e.target.value ? { followUpOn: e.target.value } : { noFollowUp: true })} /></Field>
          </div>
        )}
        <ErrorNote error={work.error ?? end.error} />
        {x.isRequester && x.state !== 'Closed' && (
          <div className="actions end">
            {x.state === 'Solved' && <span className="hint">{t('help.closesOn', { at: time(x.closesOn!) })}</span>}
            {isOver ? <button className="primary" onClick={() => setRating(true)}>{t('help.rate')}</button> : <button disabled={end.isPending} onClick={() => end.mutate(undefined)}>{t('help.noLongerNeeded')}</button>}
          </div>
        )}
        {x.isRequester && x.state === 'Closed' && !x.rating && x.solvedAt && <div className="actions end"><button onClick={() => setRating(true)}>{t('help.rate')}</button></div>}
      </Card>
      <Card title={t('eng.course')}>
        <ul className="feed">
          {x.entries.map((e) => e.kind === 'Step' ? <li key={e.order} className="quiet"><small>{step(e.text)} · {e.byName} · {time(e.at)}</small></li> : (
            <li key={e.order}>
              <small><b>{e.byName}</b> · {time(e.at)} {e.kind === 'Note' && <span className="status wait">{t('help.onlyHelpers')}</span>}</small>
              {e.text && <p className="long">{e.text}</p>}
              {e.fileId && <p><button className="link" onClick={() => download(`${path}/files/${e.fileId}`, e.fileName!)}>{e.fileName}</button></p>}
            </li>
          ))}
        </ul>
        {x.state !== 'Closed' && (
          <form className="gap-above" onSubmit={(e) => { e.preventDefault(); write.mutate(undefined); }}>
            {!x.isRequester && x.canDraft && <p className="bar-above"><button type="button" disabled={draft.isPending} onClick={() => draft.mutate(undefined)}>{t(draft.isPending ? 'thinking' : 'help.draft')}</button></p>}
            {!x.isRequester && replies.data && replies.data.length > 0 && (
              <Field label={t('help.useReply')}><select className="fit-content" value="" onChange={(e) => {
                const r = replies.data.find((y) => y.id === e.target.value)!.data;
                const words = ((language === 'bn' && r.textBn) || r.text).replaceAll('{name}', x.requester ?? '').replaceAll('{number}', x.number).replaceAll('{helper}', me.displayName);
                setText(text ? `${text}\n\n${words}` : words);
              }}><option value="">{t('choose')}</option>{replies.data.filter((r) => !r.data.categoryId || r.data.categoryId === x.categoryId).map((r) => <option key={r.id} value={r.id}>{r.data.name}</option>)}</select></Field>
            )}
            {sources && <p className="notice">{t('draftText')} {sources.length > 0 && <>{t('sources')}: {sources.map((s, i) => <span key={s.link + s.title}>{i > 0 && ', '}<Link to={s.link} target="_blank">{s.title}</Link></span>)}</>}</p>}
            <Field label={t(x.isRequester ? (x.state === 'Solved' ? 'help.notSolved' : 'help.write') : 'help.answer')}><textarea value={text} required maxLength={8000} onChange={(e) => setText(e.target.value)} /></Field>
            {!x.isRequester && <label className="check"><input type="checkbox" checked={isNote} onChange={(e) => { setIsNote(e.target.checked); setThen(''); }} />{t('help.asNote')}</label>}
            <ErrorNote error={write.error ?? attach.error ?? draft.error} />
            <div className="actions end">
              <Attach text={t('eng.attach')} busy={attach.isPending} onFile={(file) => attach.mutate(file)} />
              {!x.isRequester && !isNote && <select className="fit-content" aria-label={t('help.then')} value={then} onChange={(e) => setThen(e.target.value)}><option value="">{t('help.then.stays')}</option><option value="Waiting">{t('help.then.Waiting')}</option><option value="Solved">{t('help.then.Solved')}</option></select>}
              <button className="primary" disabled={write.isPending}>{t('send')}</button>
            </div>
          </form>
        )}
      </Card>
      {rating && <StarsDialog title={t('help.rate')} note={t('help.rateNote')} path={`${path}/rating`} stars={x.rating} text={x.ratingNote} noteAs="note" onClose={() => setRating(false)} />}
      {movingTo && <FormDialog title={t('help.moveTo', { name: movingTo.name })} submit={t('help.move')} onClose={() => setMovingTo(undefined)} error={away.error} busy={away.isPending} onSubmit={() => away.mutate(movingTo.id)}><p className="wide">{t('help.leavesYou')}</p></FormDialog>}
    </>
  );
}

function Queue({ desk, me }: { desk: Desk; me: Me }) {
  const { t, n, time } = useI18n();
  const navigate = useNavigate();
  const [view, setView] = useState<QueueView>('Open');
  const [category, setCategory] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [asking, setAsking] = useState(false);
  const query = new URLSearchParams({ view, ...(category && { categoryId: category }), ...(useDelayed(search) && { search }) });
  const list = useApi<TicketQueue>(`/helpdesk/tickets?${query}&page=${page}`, true, 60_000);
  const c = list.data?.counts;
  const counts: Partial<Record<QueueView, number | undefined>> = { Open: c?.open, Mine: c?.mine, Free: c?.free, Late: c?.late, Waiting: c?.waiting };
  return (
    <Card title={t('help.tab.queue')} actions={<><button onClick={() => download(`/helpdesk/tickets.xlsx?${query}`, 'tickets.xlsx')}>{t('excel')}</button>{(me.roles.includes('HrAdmin') || me.roles.includes('HrHead') || me.roles.includes('HelpdeskAgent')) && <button onClick={() => setAsking(true)}>{t('help.askForSomebody')}</button>}</>}>
      <div className="filters">
        <Field label={t('show')}><select value={view} onChange={(e) => { setView(e.target.value as QueueView); setPage(1); }}>{views.map((v) => <option key={v} value={v}>{t(`help.view.${v}`)}{counts[v] !== undefined && ` (${n(counts[v]!)})`}</option>)}</select></Field>
        <Field label={t('help.about')}><select value={category} onChange={(e) => { setCategory(e.target.value); setPage(1); }}><option value="">{t('all')}</option>{desk.categories.filter((x) => x.canHelp).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
        <Field label={t('help.search')}><input type="search" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} /></Field>
      </div>
      <Loaded query={list}>{(l) => l.items.length === 0 ? <p className="empty">{t('help.queueEmpty')}</p> : (
        <>
          <div className="scroll">
            <table>
              <thead><tr><th>{t('number')}</th><th>{t('help.subject')}</th><th>{t('help.from')}</th><th>{t('help.helper')}</th><th>{t('help.solveBy')}</th><th>{t('state')}</th></tr></thead>
              <tbody>{l.items.map((x) => (
                <tr key={x.id}>
                  <td className="nowrap"><Link to={`/helpdesk/tickets/${x.id}`}>{x.number}</Link></td><td><b>{x.subject}</b><br /><small>{x.category}{x.isConfidential && ` · ${t('help.confidential')}`}</small></td><td>{x.requester}</td><td>{x.helperName ?? <span className="status wait">{t('help.nobodyYet')}</span>}</td>
                  <td>{time(x.answeredAt || x.state === 'Solved' || x.state === 'Closed' ? x.solveDue : x.answerDue)} {x.isLate && <span className="status bad">{t('eng.late')}</span>}</td><td><State value={x.state} /> <Urgency value={x.priority} /></td>
                </tr>
              ))}</tbody>
            </table>
          </div>
          <Pager total={l.total} size={l.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {asking && <AskDialog desk={desk} forOthers onClose={() => setAsking(false)} onSent={(id) => navigate(`/helpdesk/tickets/${id}`)} />}
    </Card>
  );
}

function Articles({ desk }: { desk: Desk }) {
  const { t, n } = useI18n();
  const [search, setSearch] = useState('');
  const [category, setCategory] = useState('');
  const [editing, setEditing] = useState(false);
  const navigate = useNavigate();
  const list = useApi<ArticleList>('/helpdesk/articles');
  const words = search.trim().toLowerCase();
  return (
    <Loaded query={list}>{(l) => {
      const shown = l.items.filter((a) => (!category || a.categoryId === category) && (!words || `${a.title} ${a.text}`.toLowerCase().includes(words)));
      return (
        <Card title={t('help.tab.articles')} actions={l.canWrite && <button className="primary" onClick={() => setEditing(true)}>{t('help.newArticle')}</button>}>
          <div className="filters">
            <Field label={t('help.searchArticles')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
            <Field label={t('help.about')}><select value={category} onChange={(e) => setCategory(e.target.value)}><option value="">{t('all')}</option>{desk.categories.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field>
          </div>
          {shown.length === 0 ? <p className="empty">{t('help.noArticles')}</p> : (
            <ul className="feed">
              {shown.map((a) => (
                <li key={a.id}>
                  <p><Link to={`/helpdesk/articles/${a.id}`}><b>{a.title}</b></Link> {!a.isPublished && <span className="status wait">{t('notPublished')}</span>}</p>
                  <p className="long">{a.text}</p>
                  <small>{[a.category, l.canWrite && t('help.votes', { helped: n(a.helped), not: n(a.didNot) })].filter(Boolean).join(' · ')}</small>
                </li>
              ))}
            </ul>
          )}
          {editing && <ArticleDialog onClose={() => setEditing(false)} onSaved={(id) => navigate(`/helpdesk/articles/${id}`)} />}
        </Card>
      );
    }}</Loaded>
  );
}

function ArticleDialog({ article, onClose, onSaved }: { article?: Article; onClose: () => void; onSaved?: (id: string) => void }) {
  const { t } = useI18n();
  const desk = useApi<Desk>('/helpdesk');
  const d = article?.data;
  const save = useSave((form) => {
    const body = { categoryId: form.get('categoryId') || null, title: form.get('title'), titleBn: form.get('titleBn') || null, text: form.get('text'), textBn: form.get('textBn') || null, isPublished: form.has('isPublished') };
    return article ? api.put<{ id: string }>(`/helpdesk/articles/${article.id}`, body) : api.post<{ id: string }>('/helpdesk/articles', body);
  }, (r) => { onClose(); onSaved?.(r.id); });
  return (
    <FormDialog title={t(article ? 'help.article' : 'help.newArticle')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('help.titleEn')}><input name="title" required maxLength={200} defaultValue={d?.title} /></Field>
      <Field label={t('help.titleBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={d?.titleBn ?? ''} /></Field>
      <div className="wide"><Field label={t('help.textEn')}><textarea name="text" className="big" required maxLength={8000} defaultValue={d?.text} /></Field></div>
      <div className="wide"><Field label={t('help.textBn')}><textarea name="textBn" className="big" lang="bn" maxLength={8000} defaultValue={d?.textBn ?? ''} /></Field></div>
      <Loaded query={desk}>{(s) => <Field label={t('help.about')}><select name="categoryId" defaultValue={d?.categoryId ?? ''}><option value="">{t('none')}</option>{s.categories.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field>}</Loaded>
      <Check name="isPublished" on={d?.isPublished ?? true}>{t('help.everybodyReads')}</Check>
    </FormDialog>
  );
}

export function ArticlePage() {
  const { id } = useParams();
  const { t, date } = useI18n();
  const navigate = useNavigate();
  const message = useMessage();
  const [open, setOpen] = useState<'edit' | 'remove'>();
  const article = useApi<Article>(`/helpdesk/articles/${id}`);
  const vote = useSend((helped: boolean) => api.post(`/helpdesk/articles/${id}/vote`, { helped }), () => message(t('thanks')));
  const remove = useSend(() => api.remove(`/helpdesk/articles/${id}`), () => { message(t('removed')); navigate('/helpdesk?tab=articles'); });
  return (
    <Loaded query={article}>{(a) => (
      <Page title={a.title} note={<>{t('help.changedOn', { date: date(a.changedOn), name: a.changedBy })} {!a.isPublished && <span className="status wait">{t('notPublished')}</span>}</>} actions={<><Link to="/helpdesk?tab=articles">{t('help.toArticles')}</Link>{a.canWrite && <><button onClick={() => setOpen('edit')}>{t('edit')}</button><button className="danger" onClick={() => setOpen('remove')}>{t('remove')}</button></>}</>}>
        <Card>
          <p className="long">{a.text}</p>
          {a.canVote && (
            <div className="actions end">
              <span>{t('help.didItHelp')}</span>
              <button aria-pressed={a.myVote === true} disabled={vote.isPending} onClick={() => vote.mutate(true)}>{t('answerYes')}</button><button aria-pressed={a.myVote === false} disabled={vote.isPending} onClick={() => vote.mutate(false)}>{t('answerNo')}</button>
              <Link className="button" to={`/helpdesk?new=1&subject=${encodeURIComponent(a.title)}&about=${a.categoryId ?? ''}`}>{t('help.ask')}</Link>
            </div>
          )}
          <ErrorNote error={vote.error} />
        </Card>
        {open === 'edit' && <ArticleDialog article={a} onClose={() => setOpen(undefined)} />}
        {open === 'remove' && <FormDialog title={t('remove')} submit={t('remove')} onClose={() => setOpen(undefined)} error={remove.error} busy={remove.isPending} onSubmit={() => remove.mutate(undefined)}><p className="wide">{t('help.removeArticle', { name: a.title })}</p></FormDialog>}
      </Page>
    )}</Loaded>
  );
}

function Report() {
  const { t, n, month } = useI18n();
  const [from, setFrom] = useState(addDays(today(), -90));
  const [to, setTo] = useState(today());
  const report = useApi<HelpReport>(`/helpdesk/report?from=${from}&to=${to}`, !!from && !!to);
  const share = (value: number | null) => (value === null ? '–' : t('percent', { n: value }));
  const table = (title: string, first: string, rows: { key: string; name: string; numbers: HelpNumbers }[]) => rows.length > 0 && (
    <Card title={title}>
      <div className="scroll"><table>
        <thead><tr><th>{first}</th><th className="num">{t('help.tickets')}</th><th className="num">{t('help.stillOpen')}</th><th className="num">{t('help.answeredInTime')}</th><th className="num">{t('help.solvedInTime')}</th><th className="num">{t('help.openedAgain')}</th><th>{t('help.rating')}</th></tr></thead>
        <tbody>{rows.map((r) => <tr key={r.key}><td><b>{r.name}</b></td><td className="num">{n(r.numbers.count)}</td><td className="num">{n(r.numbers.open)}</td><td className="num">{share(r.numbers.answeredInTime)}</td><td className="num">{share(r.numbers.solvedInTime)}</td><td className="num">{n(r.numbers.reopened)}</td><td>{r.numbers.stars ? <><Stars value={r.numbers.stars} /> {n(r.numbers.stars)} ({n(r.numbers.ratings)})</> : '–'}</td></tr>)}</tbody>
      </table></div>
    </Card>
  );
  return (
    <>
      <div className="card filters"><Field label={t('from')}><input type="date" value={from} max={to} onChange={(e) => setFrom(e.target.value)} /></Field><Field label={t('to')}><input type="date" value={to} min={from} onChange={(e) => setTo(e.target.value)} /></Field></div>
      <Loaded query={report}>{(r) => r.total.count === 0 ? <p className="card empty">{t('noData')}</p> : (
        <>
          <div className="kpis">
            <Card><span>{t('help.tickets')}</span><strong>{n(r.total.count)}</strong><small>{t('help.openN', { n: r.total.open })}</small></Card>
            <Card><span>{t('help.answeredInTime')}</span><strong>{share(r.total.answeredInTime)}</strong></Card>
            <Card><span>{t('help.solvedInTime')}</span><strong>{share(r.total.solvedInTime)}</strong><small>{t('help.reopenedN', { n: r.total.reopened })}</small></Card>
            <Card><span>{t('help.rating')}</span><strong>{r.total.stars ? n(r.total.stars) : '–'}</strong><small>{t('help.ratingsN', { n: r.total.ratings })}</small></Card>
          </div>
          <Card title={t('help.byMonth')}><ul className="bars wide-names">{r.months.map((m) => <li key={m.month}><span>{month(m.month)}</span><i style={{ inlineSize: `${(100 * m.count) / Math.max(...r.months.map((x) => x.count))}%` }} /><b>{n(m.count)}</b></li>)}</ul></Card>
          {table(t('help.bySubject'), t('help.about'), r.categories)}
          {table(t('help.byHelper'), t('help.helper'), r.helpers)}
        </>
      )}</Loaded>
    </>
  );
}

function Setup({ isHead }: { isHead: boolean }) {
  const { t, n, clock } = useI18n();
  const [editing, setEditing] = useState<HelpSettings['categories'][number] | 'new'>();
  const settings = useApi<HelpSettings>('/helpdesk/settings');
  const save = useSave((form) => api.put('/helpdesk/settings', { opens: form.get('opens'), closes: form.get('closes'), closeDays: Number(form.get('closeDays')), emailCategoryId: form.get('emailCategoryId') || null }));
  return (
    <Loaded query={settings}>{(s) => (
      <>
        <Card title={t('help.subjects')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('help.newSubject')}</button>}>
          <p className="hint">{t('help.subjectsNote')}</p>
          <div className="scroll"><table>
            <thead><tr><th>{t('help.about')}</th><th className="num">{t('help.answerHours')}</th><th className="num">{t('help.solveHours')}</th><th>{t('help.whoAnswers')}</th><th /></tr></thead>
            <tbody>{s.categories.map((c) => (
              <tr key={c.id}><td><b>{c.data.name}</b> {c.data.isConfidential && <span className="status wait">{t('help.confidential')}</span>} {c.data.isRetired && <span className="status">{t('notUsed')}</span>}<br /><small lang="bn">{c.data.nameBn}</small></td><td className="num">{n(c.data.answerHours)}</td><td className="num">{n(c.data.solveHours)}</td>
                <td>{c.data.helpers.map((h) => s.people.find((p) => p.userId === h)?.name ?? h).join(', ') || t('help.everyHelper')}</td><td><button className="link" onClick={() => setEditing(c)}>{t('edit')}</button></td></tr>
            ))}</tbody>
          </table></div>
        </Card>
        <Card title={t('help.hoursTitle')}>
          <p className="hint">{t('help.hoursNote', { from: clock(s.settings.opens), to: clock(s.settings.closes) })}</p>
          <form className="filters" key={JSON.stringify(s.settings)} onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
            <Field label={t('help.opens')}><input name="opens" type="time" required defaultValue={s.settings.opens.slice(0, 5)} /></Field><Field label={t('help.closes')}><input name="closes" type="time" required defaultValue={s.settings.closes.slice(0, 5)} /></Field>
            <Field label={t('help.closeDays')}><input name="closeDays" type="number" required min={1} max={90} defaultValue={s.settings.closeDays} /></Field>
            <Field label={t('help.emailSubject')}><select name="emailCategoryId" defaultValue={s.settings.emailCategoryId ?? ''}><option value="">{t('help.emailOff')}</option>{s.categories.filter((c) => !c.data.isRetired).map((c) => <option key={c.id} value={c.id}>{c.data.name}</option>)}</select></Field><button className="primary fit" disabled={save.isPending}>{t('save')}</button>
          </form>
          <p className="hint">{t(s.hasMailbox ? 'help.emailNote' : 'help.emailMissing')}</p>
          <ErrorNote error={save.error} />
        </Card>
        {editing && <SubjectDialog category={editing === 'new' ? undefined : editing} people={s.people} isHead={isHead} onClose={() => setEditing(undefined)} />}
      </>
    )}</Loaded>
  );
}

/** Words that helpers use again and again. */
function Replies({ desk }: { desk: Desk }) {
  const { t } = useI18n();
  const [editing, setEditing] = useState<HelpReply | 'new'>();
  const replies = useApi<HelpReply[]>('/helpdesk/replies');
  const d = editing && editing !== 'new' ? editing.data : undefined;
  const save = useSave((form) => {
    const body = { name: form.get('name'), text: form.get('text'), textBn: form.get('textBn') || null, categoryId: form.get('categoryId') || null };
    return editing === 'new' ? api.post('/helpdesk/replies', body) : api.put(`/helpdesk/replies/${(editing as HelpReply).id}`, body);
  }, () => setEditing(undefined));
  const remove = useSend((id: string) => api.remove(`/helpdesk/replies/${id}`));
  return (
    <Card title={t('help.tab.replies')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('help.newReply')}</button>}>
      <p className="hint">{t('help.repliesNote')}</p>
      <ErrorNote error={remove.error} />
      <Loaded query={replies}>{(all) => all.length === 0 ? <p className="empty">{t('help.noReplies')}</p> : (
        <ul className="feed">{all.map((r) => (
          <li key={r.id}><p><b>{r.data.name}</b> {r.data.categoryId && <small>{desk.categories.find((c) => c.id === r.data.categoryId)?.name}</small>}</p><p className="long">{r.data.text}</p>
            <p><button className="link" onClick={() => setEditing(r)}>{t('edit')}</button> <button className="link" disabled={remove.isPending} onClick={() => remove.mutate(r.id)}>{t('remove')}</button></p></li>
        ))}</ul>
      )}</Loaded>
      {editing && (
        <FormDialog title={t(editing === 'new' ? 'help.newReply' : 'edit')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Field label={t('name')}><input name="name" required maxLength={100} defaultValue={d?.name} /></Field>
          <Field label={t('help.about')}><select name="categoryId" defaultValue={d?.categoryId ?? ''}><option value="">{t('all')}</option>{desk.categories.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field>
          <div className="wide"><Field label={t('help.textEn')}><textarea name="text" required maxLength={4000} defaultValue={d?.text} /></Field></div>
          <div className="wide"><Field label={t('help.textBn')}><textarea name="textBn" lang="bn" maxLength={4000} defaultValue={d?.textBn ?? ''} /></Field></div>
          <p className="wide hint">{t('help.fillIns', { name: '{name}', number: '{number}', helper: '{helper}' })}</p>
        </FormDialog>
      )}
    </Card>
  );
}

function SubjectDialog({ category: c, people, isHead, onClose }: { category?: { id: string; data: HelpCategory }; people: HelpSettings['people']; isHead: boolean; onClose: () => void }) {
  const { t } = useI18n();
  const locked = !!c?.data.isConfidential && !isHead;
  const save = useSave((form) => {
    const text = (key: string) => form.get(key) || null;
    const body = { name: form.get('name'), nameBn: text('nameBn'), about: text('about'), aboutBn: text('aboutBn'), answerHours: Number(form.get('answerHours')), solveHours: Number(form.get('solveHours')), isConfidential: locked || form.has('isConfidential'), helpers: locked ? c!.data.helpers : form.getAll('helpers'), sharesOut: form.has('sharesOut'), isRetired: form.has('isRetired') };
    return c ? api.put(`/helpdesk/categories/${c.id}`, body) : api.post('/helpdesk/categories', body);
  }, onClose);
  return (
    <FormDialog title={t(c ? 'help.aSubject' : 'help.newSubject')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('nameEn')}><input name="name" required maxLength={100} defaultValue={c?.data.name} /></Field><Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={100} defaultValue={c?.data.nameBn ?? ''} /></Field>
      <Field label={t('lms.aboutEn')}><input name="about" maxLength={200} defaultValue={c?.data.about ?? ''} /></Field><Field label={t('lms.aboutBn')}><input name="aboutBn" lang="bn" maxLength={200} defaultValue={c?.data.aboutBn ?? ''} /></Field>
      <Field label={t('help.answerHours')}><input name="answerHours" type="number" required min={1} max={1000} defaultValue={c?.data.answerHours ?? 8} /></Field><Field label={t('help.solveHours')}><input name="solveHours" type="number" required min={1} max={5000} defaultValue={c?.data.solveHours ?? 24} /></Field>
      <fieldset className="wide" disabled={locked}><legend>{t('help.whoAnswers')}</legend><p className="hint">{t('help.whoAnswersNote')}</p><div className="checks">{people.map((p) => <Check key={p.userId} name="helpers" value={p.userId} on={c?.data.helpers.includes(p.userId)}>{p.name}</Check>)}</div></fieldset>
      <div className="wide"><Check name="isConfidential" on={c?.data.isConfidential} disabled={locked}>{t('help.isConfidential')}</Check><Check name="sharesOut" on={c?.data.sharesOut}>{t('help.sharesOut')}</Check>{c && <Check name="isRetired" on={c.data.isRetired}>{t('notUsed')}</Check>}</div>
      {locked && <p className="wide notice">{t('help.onlyHeadChanges')}</p>}
    </FormDialog>
  );
}
