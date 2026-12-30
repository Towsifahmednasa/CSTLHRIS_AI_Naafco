import qrcode from 'qrcode-generator';
import { useEffect, useMemo } from 'react';
import { Link, Route, Routes, useNavigate, useParams } from 'react-router-dom';
import { useApi, type CertificateCheck, type CertificatePaper } from '../api';
import { LanguageChoice } from '../App';
import { useI18n } from '../i18n';
import { Facts, Field, Loaded, Page, useFreshNames } from '../ui';
import { Letterhead } from './Company';
import { CertificateStatus } from './Training';

/** The certificate in the language of the screen, to print or to save as a PDF. */
export function CertificatePage() {
  const { id } = useParams();
  const { t, date, language } = useI18n();
  const paper = useApi<CertificatePaper>(`/training/certificates/${id}`);
  return (
    <Loaded query={paper}>{(c) => {
      const isBangla = language === 'bn';
      const address = `${c.publicAddress ?? location.origin}/verify/${c.companyCode}/${c.number}`;
      return (
        <Page title={(isBangla && c.titleBn) || c.title} note={<>{c.holder} <CertificateStatus value={c.state} />{c.reason && ` ${c.reason}`}</>} actions={c.state === 'Valid' && <button className="primary" onClick={() => window.print()}>{t('print')}</button>}>
          <article className="certificate">
            <div className="from"><Letterhead name={c.company} bangla={isBangla} /></div>
            <h2>{(isBangla && c.headingBn) || c.heading}</h2>
            <p>{t('lms.paper.given')}</p>
            <p className="holder">{c.holder}</p>
            <p>{t('lms.paper.for')}</p>
            <p className="course">{(isBangla && c.titleBn) || c.title}</p>
            {c.percent !== null && <p>{t('lms.paper.result', { n: c.percent })}{c.grade && ` · ${c.grade}`}</p>}
            <div className="foot">
              <div className="signs"><Signature name={c.signer} title={c.signerTitle} />{c.secondSigner && <Signature name={c.secondSigner} title={c.secondSignerTitle} />}</div>
              <dl><dt>{t('lms.paper.date')}</dt><dd>{date(c.issuedOn)}</dd>{c.validUntil && <><dt>{t('lms.validUntil')}</dt><dd>{date(c.validUntil)}</dd></>}<dt>{t('lms.paper.number')}</dt><dd>{c.number}</dd></dl>
              <figure><Code text={address} /><figcaption>{t('lms.paper.check')}</figcaption></figure>
            </div>
            {c.state !== 'Valid' && <p className="stamp">{t(`lms.certificate.${c.state}`)}</p>}
          </article>
          <p className="hint">{t('lms.paper.address')} <a href={address}>{address}</a></p>
        </Page>
      );
    }}</Loaded>
  );
}

function Signature({ name, title }: { name: string; title: string | null }) {
  return <div className="sign"><b>{name}</b><span>{title}</span></div>;
}

export function Code({ text }: { text: string }) {
  const { t } = useI18n();
  const [size, path] = useMemo(() => {
    const code = qrcode(0, 'M');
    code.addData(text);
    code.make();
    const count = code.getModuleCount();
    let d = '';
    for (let y = 0; y < count; y++) for (let x = 0; x < count; x++) if (code.isDark(y, x)) d += `M${x + 4} ${y + 4}h1v1h-1z`;
    return [count + 8, d] as const; // four empty modules on each side, or phones do not find it
  }, [text]);
  return <svg viewBox={`0 0 ${size} ${size}`} role="img" aria-label={t('lms.paper.code')} shapeRendering="crispEdges"><rect width={size} height={size} fill="#fff" /><path d={path} /></svg>;
}

/** Open to anybody: is this certificate real, and does it still count? */
export function Verify() {
  useFreshNames();
  return <Routes><Route path="/:company/:number?" element={<VerifyPage />} /><Route path="*" element={<VerifyPage />} /></Routes>;
}

function VerifyPage() {
  const { company = '', number } = useParams();
  const { t, date } = useI18n();
  const navigate = useNavigate();
  const check = useApi<CertificateCheck>(`/public-training/${encodeURIComponent(company)}/certificates/${encodeURIComponent(number ?? '')}`, !!company && !!number);
  useEffect(() => { document.title = t('lms.verify.title'); }, [t]);
  const missing = check.error && 'status' in check.error && check.error.status === 404;
  return (
    <div className="careers">
      <header><b>{t('lms.verify.title')}</b><LanguageChoice /></header>
      <main>
        {number && (missing ? <p className="card error" role="alert">{t('lms.verify.unknown')}</p> : (
          <Loaded query={check}>{(c) => (
            <section className="card">
              <h2>{t(`lms.verify.${c.state}`, { company: c.company })}</h2>
              <Facts items={[[t('lms.verify.holder'), <b>{c.holder}</b>], [t('lms.course'), c.title], [t('lms.paper.date'), date(c.issuedOn)], [t('lms.validUntil'), c.validUntil ? date(c.validUntil) : t('noEnd')], [t('lms.paper.number'), c.number], [t('state'), <CertificateStatus value={c.state} />]]} />
              <p className="hint">{t('lms.verify.initials')}</p>
            </section>
          )}</Loaded>
        ))}
        {company ? (
          <form className="card" onSubmit={(e) => { e.preventDefault(); navigate(`/verify/${company}/${encodeURIComponent(String(new FormData(e.currentTarget).get('number')).trim().toUpperCase())}`); }}>
            <h2>{t(number ? 'lms.verify.another' : 'lms.verify.enter')}</h2>
            <div className="form"><Field label={t('lms.paper.number')}><input name="number" required placeholder="XXXX-XXXX-XXXX" maxLength={20} /></Field></div>
            <div className="actions end"><button className="primary">{t('lms.verify.check')}</button></div>
          </form>
        ) : <p className="card empty">{t('pageMissing')} <Link to="/">{t('home')}</Link></p>}
      </main>
    </div>
  );
}
