import { useState } from 'react';
import { api, session, useApi, type AppOffer, type MySecurity } from '../api';
import { useI18n } from '../i18n';
import { Card, Facts, Field, FormDialog, Loaded, Page, useMessage, useSend } from '../ui';
import { Code } from './Certificate';

/** The picture that an authenticator app reads, and the same key for typing it in. */
export function AppConnection({ offer }: { offer: AppOffer }) {
  const { t } = useI18n();
  return (
    <div className="wide connect">
      <Code text={offer.address} />
      <div><p>{t('my.scan')}</p><p className="hint">{t('my.orType')}</p><p><code>{offer.secret.match(/.{1,4}/g)!.join(' ')}</code></p></div>
    </div>
  );
}

export function CodeField({ spare = false }: { spare?: boolean }) {
  const { t } = useI18n();
  return <Field label={t(spare ? 'my.codeOrSpare' : 'my.code')}><input name="code" required autoFocus autoComplete="one-time-code" inputMode={spare ? 'text' : 'numeric'} maxLength={20} /></Field>;
}

export function SpareCodes({ codes }: { codes: string[] }) {
  const { t } = useI18n();
  const message = useMessage();
  return (
    <div className="wide">
      <p>{t('my.spareNote')}</p>
      <ul className="codes">{codes.map((c) => <li key={c}><code>{c}</code></li>)}</ul>
      {/* The browser offers this over https only. */}
      {'clipboard' in navigator && <button type="button" onClick={() => navigator.clipboard.writeText(codes.join('\n')).then(() => message(t('my.copied')))}>{t('my.copy')}</button>}
    </div>
  );
}

type Asking = 'connect' | 'codes' | 'remove' | 'password';

export function MySecurityPage() {
  const { t, n, time } = useI18n();
  const message = useMessage();
  const security = useApi<MySecurity>('/me/security');
  const [asking, setAsking] = useState<Asking>();
  const [codes, setCodes] = useState<string[]>();
  const everywhere = useSend(() => api.post<{ token: string }>('/me/security/sign-out-everywhere', {}), ({ token }) => { session.start(token); message(t('my.signedOutOthers')); });
  return (
    <Page title={t('my.title')} note={t('my.note')}>
      <Loaded query={security}>{(s) => !s.hasAccount ? <Card><p>{t('my.elsewhere')}</p></Card> : (
        <>
          <Card title={t('my.secondStep')} actions={s.hasSecondStep
            ? <><button onClick={() => setAsking('codes')}>{t('my.newCodes')}</button>{!s.isNeeded && <button className="danger" onClick={() => setAsking('remove')}>{t('my.disconnect')}</button>}</>
            : <button className="primary" onClick={() => setAsking('connect')}>{t('my.connect')}</button>}>
            <p>{t('my.secondStepNote')}</p>
            <Facts items={[[t('state'), <span className={`status ${s.hasSecondStep ? 'good' : s.isNeeded ? 'bad' : ''}`}>{t(s.hasSecondStep ? 'my.on' : 'my.off')}</span>],
              ...(s.hasSecondStep ? [[t('my.codesLeft'), n(s.codesLeft)] as [string, string]] : [])]} />
            {s.isNeeded && <p className="hint">{t('my.needed')}</p>}
          </Card>
          <Card title={t('password')} actions={<button onClick={() => setAsking('password')}>{t('changePassword')}</button>}>
            <Facts items={[[t('my.lastSignIn'), s.lastSignInAt && time(s.lastSignInAt)]]} />
          </Card>
          <Card title={t('my.others')} actions={<button disabled={everywhere.isPending} onClick={() => everywhere.mutate(undefined)}>{t('my.signOutOthers')}</button>}><p>{t('my.othersNote')}</p></Card>
          {asking === 'connect' && <ConnectDialog onClose={() => setAsking(undefined)} onCodes={setCodes} />}
          {asking === 'password' && <PasswordDialog least={s.leastPassword} onClose={() => setAsking(undefined)} />}
          {(asking === 'codes' || asking === 'remove') && <ConfirmDialog what={asking} onClose={() => setAsking(undefined)} onCodes={setCodes} />}
          {codes && <FormDialog title={t('my.spare')} onClose={() => setCodes(undefined)} onSubmit={() => setCodes(undefined)} error={null} busy={false}><SpareCodes codes={codes} /></FormDialog>}
        </>
      )}</Loaded>
    </Page>
  );
}

const Password = () => {
  const { t } = useI18n();
  return <Field label={t('my.password')}><input name="password" type="password" required autoComplete="current-password" /></Field>;
};

function ConnectDialog({ onClose, onCodes }: { onClose: () => void; onCodes: (codes: string[]) => void }) {
  const { t } = useI18n();
  const [offer, setOffer] = useState<AppOffer>();
  const start = useSend((password: unknown) => api.post<AppOffer>('/me/security/app', { password }), setOffer);
  const confirm = useSend((code: unknown) => api.post<{ recoveryCodes: string[] }>('/me/security/app/confirm', { code }), (r) => { onClose(); onCodes(r.recoveryCodes); });
  return offer ? (
    <FormDialog key="code" title={t('my.connect')} submit={t('my.confirm')} onClose={onClose} error={confirm.error} busy={confirm.isPending} onSubmit={(form) => confirm.mutate(form.get('code'))}>
      <AppConnection offer={offer} /><CodeField />
    </FormDialog>
  ) : (
    <FormDialog key="password" title={t('my.connect')} submit={t('next')} onClose={onClose} error={start.error} busy={start.isPending} onSubmit={(form) => start.mutate(form.get('password'))}>
      <p className="wide">{t('my.appNote')}</p><Password />
    </FormDialog>
  );
}

function ConfirmDialog({ what, onClose, onCodes }: { what: 'codes' | 'remove'; onClose: () => void; onCodes: (codes: string[]) => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((password: unknown) => api.post<{ recoveryCodes?: string[] }>(`/me/security/app/${what}`, { password }), (r) => { onClose(); if (r.recoveryCodes) onCodes(r.recoveryCodes); else message(t('saved')); });
  const title = t(what === 'codes' ? 'my.newCodes' : 'my.disconnect');
  return (
    <FormDialog title={title} submit={title} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form.get('password'))}>
      <p className="wide">{t(what === 'codes' ? 'my.newCodesNote' : 'my.disconnectNote')}</p><Password />
    </FormDialog>
  );
}

function PasswordDialog({ least, onClose }: { least: number; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((form: FormData) => api.post<{ token: string }>('/me/security/password', Object.fromEntries(form)), ({ token }) => { session.start(token); message(t('saved')); onClose(); });
  return (
    <FormDialog title={t('changePassword')} submit={t('save')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
      <Password />
      <Field label={t('my.newPassword', { n: least })}><input name="newPassword" type="password" required minLength={least} maxLength={128} autoComplete="new-password" /></Field>
      <p className="hint wide">{t('my.othersNote')}</p>
    </FormDialog>
  );
}
