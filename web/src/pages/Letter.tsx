import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useApi, type Letter } from '../api';
import { useI18n } from '../i18n';
import { useMoreFacts } from '../more';
import { Loaded, Page } from '../ui';

/** The offer letter in the language of the screen. It can be corrected here before it is printed or saved as PDF. */
export function LetterPage() {
  const { id } = useParams();
  const { t, language, date, money } = useI18n();
  const more = useMoreFacts();
  const letter = useApi<Letter>(`/recruitment/applications/${id}/letter`);
  return (
    <>
      <Link to={`/applications/${id}`}>{t('backToCandidate')}</Link>
      <Loaded query={letter}>{(l) => {
        const values: Record<string, string> = {
          today: date(l.today), candidate: l.candidate, company: l.company, position: l.position, department: l.department, grade: l.grade, number: l.number,
          manager: l.manager ?? '–', salary: money(l.salary, l.currency), start: date(l.startDate), answerBy: l.answerBy ? date(l.answerBy) : '–',
          terms: more('offerMore', l.more).map(([name, value]) => `${name}: ${value}`).join('\n'),
        };
        return <Sheet key={language + l.text} text={l.text.replace(/\{(\w+)\}/g, (whole, name) => values[name] ?? whole).replace(/\n{3}(?=\S)/, '\n\n')} name={l.candidate} />;
      }}</Loaded>
    </>
  );
}

function Sheet({ text, name }: { text: string; name: string }) {
  const { t } = useI18n();
  const [value, setValue] = useState(text);
  return (
    <Page title={`${t('offerLetter')}: ${name}`} note={t('letterNote')} actions={<button className="primary" onClick={() => window.print()}>{t('print')}</button>}>
      <textarea className="letter" aria-label={t('offerLetter')} value={value} onChange={(e) => setValue(e.target.value)} />
      <p className="letter print-only">{value}</p>
    </Page>
  );
}
