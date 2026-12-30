import { useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, useApi, type AssetList } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, Loaded, Page, useSend } from '../ui';
import { Code } from './Certificate';

/** Stickers with a code for the things that the register shows. A phone that reads one opens the counting page. */
export function AssetLabels() {
  const { t } = useI18n();
  const [params] = useSearchParams();
  const labels = useApi<{ address: string | null; total: number; items: { id: string; tag: string; name: string; serial: string | null }[] }>(`/assets/labels?${params}`);
  return (
    <Loaded query={labels}>{(l) => (
      <Page title={t('asset.labels')} note={t('asset.labelsNote')} actions={l.items.length > 0 && <button className="primary" onClick={() => window.print()}>{t('print')}</button>}>
        {l.total > l.items.length && <p className="notice">{t('asset.labelsCut', { n: l.items.length, total: l.total })}</p>}
        {l.items.length === 0 ? <Card><p className="empty">{t('asset.noneFound')}</p></Card> : (
          <ul className="labels">{l.items.map((a) => <li key={a.id}><Code text={`${l.address ?? location.origin}/assets-admin/count?tag=${encodeURIComponent(a.tag)}`} /><div><b>{a.tag}</b><span>{a.name}</span>{a.serial && <small>{a.serial}</small>}</div></li>)}</ul>
        )}
      </Page>
    )}</Loaded>
  );
}

type Reader = { detect: (source: HTMLVideoElement) => Promise<{ rawValue: string }[]> };
const ReaderClass = (window as unknown as { BarcodeDetector?: new (options: { formats: string[] }) => Reader }).BarcodeDetector;
/** A label holds the address of this page. Other codes are taken as the number itself. */
const tagOf = (code: string) => { try { return new URL(code).searchParams.get('tag') ?? ''; } catch { return code.trim(); } };

type Seen = { tag: string; name: string | null; holder: string | null };

/** Walk through a room with the phone: read or type each number, and it is noted as seen today. */
export function AssetCount() {
  const { t, n } = useI18n();
  const [params, setParams] = useSearchParams();
  const [place, setPlace] = useState(() => localStorage.getItem('countPlace') ?? '');
  const [typed, setTyped] = useState(params.get('tag') ?? '');
  const [seen, setSeen] = useState<Seen[]>([]);
  const [camera, setCamera] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const note = useSend(async (tag: string) => {
    const { unknown } = await api.post<{ seen: number; unknown: string[] }>('/assets/seen', { tags: tag, place: place || null });
    if (unknown.length > 0) return { tag, name: null, holder: null };
    const found = (await api.get<AssetList>(`/assets?search=${encodeURIComponent(tag)}`)).items.find((a) => a.tag.toUpperCase() === tag.toUpperCase());
    return { tag, name: found?.name ?? tag, holder: found?.holder ?? null };
  }, (one: Seen) => {
    setSeen((all) => [one, ...all.filter((x) => x.tag.toUpperCase() !== one.tag.toUpperCase())]);
    setTyped('');
    setParams({}, { replace: true });
    if (!camera) input.current?.focus();
  });
  const take = (tag: string) => { if (tag && !note.isPending) note.mutate(tag); };
  return (
    <Page title={t('asset.countHere')} note={t('asset.countHereNote')}>
      <Card>
        <form className="filters" onSubmit={(e) => { e.preventDefault(); take(typed.trim()); }}>
          <Field label={t('asset.placeSeen')}><input maxLength={200} value={place} onChange={(e) => { setPlace(e.target.value); localStorage.setItem('countPlace', e.target.value); }} /></Field>
          <Field label={t('asset.tag')}><input ref={input} autoFocus required maxLength={40} autoComplete="off" autoCapitalize="characters" value={typed} onChange={(e) => setTyped(e.target.value)} /></Field>
          <button className="primary fit" disabled={note.isPending}>{t('asset.itIsHere')}</button>
          {ReaderClass && <button type="button" className="fit" aria-pressed={camera} onClick={() => setCamera(!camera)}>{t(camera ? 'asset.cameraOff' : 'asset.cameraOn')}</button>}
        </form>
        {!ReaderClass && <p className="hint">{t('asset.noReader')}</p>}
        <ErrorNote error={note.error} />
        {camera && <Camera onCode={(code) => { const tag = tagOf(code); if (!seen.some((x) => x.tag.toUpperCase() === tag.toUpperCase())) take(tag); }} />}
      </Card>
      {seen.length > 0 && (
        <Card title={t('asset.seenNow', { n: n(seen.filter((x) => x.name).length) })}>
          <ul className="requests" aria-live="polite">{seen.map((x) => <li key={x.tag}><b>{x.tag}</b><span>{x.name}{x.holder && ` · ${x.holder}`}</span><span className={`status ${x.name ? 'good' : 'bad'}`}>{t(x.name ? 'asset.noted' : 'asset.notInRegister')}</span></li>)}</ul>
        </Card>
      )}
    </Page>
  );
}

function Camera({ onCode }: { onCode: (code: string) => void }) {
  const { t } = useI18n();
  const video = useRef<HTMLVideoElement>(null);
  const [isRefused, setRefused] = useState(false);
  const tell = useRef(onCode);
  tell.current = onCode;
  useEffect(() => {
    let stream: MediaStream | undefined;
    let isOver = false;
    const reader = new ReaderClass!({ formats: ['qr_code', 'code_128', 'code_39', 'ean_13'] });
    const look = async () => {
      if (isOver) return;
      const [code] = await reader.detect(video.current!).catch(() => []);
      if (code && !isOver) tell.current(code.rawValue);
      setTimeout(look, 300);
    };
    // A browser that is not on a safe address has no camera at all.
    (navigator.mediaDevices?.getUserMedia({ video: { facingMode: 'environment' } }) ?? Promise.reject(new Error())).then(async (s) => {
      stream = s;
      if (isOver) return s.getTracks().forEach((x) => x.stop());
      video.current!.srcObject = s;
      await video.current!.play();
      look();
    }).catch(() => setRefused(true));
    return () => { isOver = true; stream?.getTracks().forEach((x) => x.stop()); };
  }, []);
  return isRefused ? <p className="notice">{t('asset.noCamera')}</p> : <video ref={video} className="viewer" muted playsInline aria-label={t('asset.cameraOn')} />;
}
