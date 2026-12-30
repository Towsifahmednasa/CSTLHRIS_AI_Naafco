import { useMutation, useQuery } from '@tanstack/react-query';
import { useEffect, useState, type FormEvent } from 'react';
import { api, ApiError, session, type AppOffer } from '../api';
import { LanguageChoice } from '../App';
import { useI18n } from '../i18n';
import { Icon } from '../icons';
import { ErrorNote, Field } from '../ui';
import { AppConnection, CodeField, SpareCodes } from './MySecurity';

type Answer = { token: string | null; recoveryCodes: string[] | null; connect: AppOffer | null };

// The provider of the company sends the person back with one of these behind the #. Read once, and taken out of the address at once.
const returned = new URLSearchParams(location.hash.slice(1));
const [ticket, problem] = [returned.get('sso'), returned.get('sso-problem')];
if (ticket || problem) history.replaceState(null, '', location.pathname);
let change: Promise<{ token: string }> | undefined;

function enter(token: string) {
  session.start(token);
  location.assign(location.pathname);
}

/** What the program is, beside the form. */
function Brand() {
  const { t } = useI18n();
  return (
    <section className="brand-side">
      <b>HRMS</b>
      <h2>{t('brandTitle')}</h2>
      <ul>{([['people', 'brandPeople'], ['payroll', 'brandPay'], ['spark', 'brandAi']] as const).map(([icon, key]) => <li key={key}><Icon name={icon} />{t(key)}</li>)}</ul>
    </section>
  );
}

export function SignIn() {
  const { t } = useI18n();
  const [company, setCompany] = useState(localStorage.getItem('company') ?? '');
  const [asked, setAsked] = useState(company);
  const [shows, setShows] = useState(false);
  const [wantsNew, setWantsNew] = useState(false);
  const [wantsCode, setWantsCode] = useState(false);
  const [offer, setOffer] = useState<AppOffer>();
  const [ready, setReady] = useState<{ token: string; codes: string[] }>();
  const [refused, setRefused] = useState<unknown>(problem && new ApiError(422, problem));
  const sso = useQuery({ queryKey: ['sso', asked], queryFn: () => api.get<{ isOn: boolean; text: string | null; onlySso: boolean }>(`/sso/${encodeURIComponent(asked)}`), enabled: asked !== '' });
  useEffect(() => {
    if (ticket) (change ??= api.post<{ token: string }>('/sso/ticket', { ticket })).then((r) => enter(r.token), setRefused);
  }, []);
  const signIn = useMutation({
    mutationFn: (form: FormData) => api.post<Answer>('/sign-in', Object.fromEntries(form)),
    onSuccess: ({ token, recoveryCodes, connect }) => {
      localStorage.setItem('company', company);
      if (connect) setOffer(connect);
      else if (recoveryCodes) setReady({ token: token!, codes: recoveryCodes });
      else enter(token!);
    },
    onError: (error) => {
      if (error instanceof ApiError && error.code === 'signin.new_password') setWantsNew(true);
      if (error instanceof ApiError && error.code === 'signin.code') setWantsCode(true);
    },
  });
  const code = signIn.error instanceof ApiError ? signIn.error.code : '';
  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setRefused(null);
    signIn.mutate(new FormData(event.currentTarget));
  };
  if (ready) return (
    <main className="sign-in"><Brand /><div className="sign-form"><h1>{t('my.spare')}</h1><SpareCodes codes={ready.codes} /><button className="primary" onClick={() => enter(ready.token)}>{t('my.haveSaved')}</button></div></main>
  );
  return (
    <main className="sign-in">
      <Brand />
      <form className="sign-form" onSubmit={submit}>
        <div className="card-head"><div>{asked && <img key={asked} className="company-logo" src={`/api/v1/sso/${encodeURIComponent(asked)}/logo`} alt="" hidden onLoad={(e) => { e.currentTarget.hidden = false; }} />}<h1>{t('signIn')}</h1><p className="hint">{t('signInNote')}</p></div><LanguageChoice /></div>
        <Field label={t('company')}><input name="company" required autoComplete="organization" value={company} onChange={(e) => setCompany(e.target.value)} onBlur={() => setAsked(company.trim())} /></Field>
        {sso.data?.isOn && <a className="button primary" href={`/api/v1/sso/${encodeURIComponent(asked)}/start`} onClick={() => localStorage.setItem('company', company)}>{sso.data.text}</a>}
        {sso.data?.isOn && !sso.data.onlySso && <p className="or"><span>{t('or')}</span></p>}
        {sso.data?.onlySso && <p className="hint">{t('my.onlySso')}</p>}
        <Field label={t('userName')}><input name="userName" required autoComplete="username" autoCapitalize="none" /></Field>
        <Field label={t('password')}><span className="with-eye"><input name="password" type={shows ? 'text' : 'password'} required autoComplete="current-password" />
          <button type="button" className="plain" aria-pressed={shows} aria-label={t('showPassword')} title={t('showPassword')} onClick={() => setShows(!shows)}><Icon name="eye" /></button></span></Field>
        {wantsNew && (
          <Field label={t('newPassword')}>
            <input name="newPassword" type="password" required minLength={12} maxLength={128} autoComplete="new-password" />
          </Field>
        )}
        {offer && <><p className="notice">{t('my.mustConnect')}</p><AppConnection offer={offer} /></>}
        {(wantsCode || offer) && <CodeField spare={!offer} />}
        {code === 'signin.new_password' ? <p className="hint" role="status">{t('chooseOwn')}</p> : code === 'signin.code' ? <p className="hint" role="status">{t('error.signin.code')}</p>
          : <ErrorNote error={signIn.error ?? refused} />}
        <button className={sso.data?.isOn ? '' : 'primary'} disabled={signIn.isPending}>{t('signIn')}</button>
        <button type="button" className="link" onClick={() => setWantsNew(!wantsNew)}>{wantsNew ? t('cancel') : t('changePassword')}</button>
        <details><summary>{t('forgotPassword')}</summary><p className="hint">{t('forgotNote')}</p></details>
      </form>
    </main>
  );
}
