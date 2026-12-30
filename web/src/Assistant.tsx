import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { api, useApi } from './api';
import { useI18n } from './i18n';
import { Link } from 'react-router-dom';
import { ErrorNote, Loaded, useMessage } from './ui';

type Turn = {
  id: string; question: string; answer: string; tools: { name: string; refused: boolean }[]; rating: 'Good' | 'Bad' | null;
  sources: { number: number; documentId: string; title: string; version: number; page: number }[]; forms: { kind: string; link: string }[];
};

const storedId = 'conversation';

export function Assistant({ onClose }: { onClose: () => void }) {
  const { t, label } = useI18n();
  const status = useApi<{ isSetUp: boolean }>('/assistant');
  const [id, setId] = useState(() => sessionStorage.getItem(storedId));
  const conversation = useApi<Turn[]>(`/assistant/conversations/${id}`, !!id);
  const turns = (id && conversation.data) || [];
  const [text, setText] = useState('');
  const end = useRef<HTMLDivElement>(null);
  const client = useQueryClient();
  const ask = useMutation({
    mutationFn: (question: string) => api.post<{ conversationId: string }>('/assistant/questions', { conversationId: id, question }),
    onSuccess: async ({ conversationId }) => {
      sessionStorage.setItem(storedId, conversationId);
      setId(conversationId);
      setText('');
      const path = `/assistant/conversations/${conversationId}`;
      await client.fetchQuery({ queryKey: [path], queryFn: () => api.get<Turn[]>(path) });
    },
  });
  useEffect(() => { end.current?.scrollIntoView({ block: 'end' }); }, [turns.length, ask.isPending]);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (text.trim() && !ask.isPending) ask.mutate(text.trim());
  };
  const restart = () => {
    sessionStorage.removeItem(storedId);
    setId(null);
    ask.reset();
  };
  return (
    <aside className="assistant" aria-label={t('assistant')}>
      <header>
        <h2>{t('assistant')}</h2>
        <div className="actions">
          {turns.length > 0 && <button className="link" onClick={restart}>{t('newConversation')}</button>}
          <button className="link" onClick={onClose}>{t('closePanel')}</button>
        </div>
      </header>
      <Loaded query={status}>{({ isSetUp }) => !isSetUp ? <p className="empty">{t('assistantOff')}</p> : (
        <>
          <div className="talk" aria-live="polite">
            <p className="hint">{t('assistantNote')}</p>
            {turns.length === 0 && !ask.isPending && (
              <div className="examples">
                {(['example.policy', 'example.waiting', 'example.leave', 'example.team', 'example.hiring'] as const).map((key) => <button key={key} onClick={() => ask.mutate(t(key))}>{t(key)}</button>)}
              </div>
            )}
            {turns.map((turn, index) => (
              <div key={index} style={{ display: 'grid', gap: 8 }}>
                <p className="question" dir="auto">{turn.question}</p>
                {/* Shown as plain text on purpose: nothing the model writes can become a link or a picture. */}
                <p className="answer" dir="auto">{turn.answer}</p>
                {turn.tools.length > 0 && (
                  <small>{t('lookedAt')}: {[...new Set(turn.tools.map((use) => label(`tool.${use.name}`, use.name) + (use.refused ? ` (${t('notAllowed')})` : '')))].join(', ')}</small>
                )}
                {turn.sources.length > 0 && (
                  <ul className="sources" aria-label={t('sources')}>
                    {turn.sources.map((s) => (
                      <li key={s.number}><Link to={`/policies/${s.documentId}?page=${s.page}`}>[{s.number}] {s.title} · {t('versionAndPage', { version: s.version, page: s.page })}</Link></li>
                    ))}
                  </ul>
                )}
                {/* The address comes from our own server, not from the model. */}
                {turn.forms.map((f) => <Link key={f.link} className="button primary" to={f.link}>{label(`form.${f.kind}`, t('openForm'))}</Link>)}
                <Rating turn={turn} />
              </div>
            ))}
            {ask.isPending && <><p className="question" dir="auto">{ask.variables}</p><p className="hint">{t('thinking')}</p></>}
            <ErrorNote error={ask.error} />
            <div ref={end} />
          </div>
          <form onSubmit={submit}>
            <textarea aria-label={t('yourQuestion')} placeholder={t('yourQuestion')} maxLength={4000} value={text} onChange={(event) => setText(event.target.value)}
              onKeyDown={(event) => { if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) submit(event); }} />
            <button className="primary" disabled={ask.isPending || !text.trim()}>{t('ask')}</button>
          </form>
        </>
      )}</Loaded>
    </aside>
  );
}

function Rating({ turn }: { turn: Turn }) {
  const { t } = useI18n();
  const message = useMessage();
  const [rating, setRating] = useState(turn.rating);
  const [comment, setComment] = useState<string>();
  const rate = useMutation({
    mutationFn: (body: { rating: 'Good' | 'Bad'; comment?: string }) => api.put(`/assistant/turns/${turn.id}/rating`, body),
    onSuccess: (_, body) => {
      setRating(body.rating);
      if (body.comment) {
        setComment(undefined);
        message(t('thanks'));
      } else if (body.rating === 'Bad') setComment('');
    },
  });
  return (
    <div className="rating">
      <button className="link" aria-pressed={rating === 'Good'} disabled={rate.isPending} onClick={() => { setComment(undefined); rate.mutate({ rating: 'Good' }); }}>{t('helpful')}</button>
      <button className="link" aria-pressed={rating === 'Bad'} disabled={rate.isPending} onClick={() => rate.mutate({ rating: 'Bad' })}>{t('notHelpful')}</button>
      {comment !== undefined && (
        <form onSubmit={(event) => { event.preventDefault(); if (comment.trim()) rate.mutate({ rating: 'Bad', comment: comment.trim() }); }}>
          <input aria-label={t('whatWasWrong')} placeholder={t('whatWasWrong')} maxLength={500} value={comment} onChange={(event) => setComment(event.target.value)} />
          <button disabled={!comment.trim()}>{t('send')}</button>
        </form>
      )}
      <ErrorNote error={rate.error} />
    </div>
  );
}
