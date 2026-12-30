import { useState } from 'react';
import { api, type BankField, type BankFormat } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, useSave } from '../ui';

const fields: BankField[] = ['Serial', 'EmployeeNo', 'Name', 'AccountName', 'AccountNo', 'BankName', 'Branch', 'RoutingNo', 'SwiftCode', 'Amount', 'Currency', 'Reference', 'FromAccount', 'Date', 'Text'];

/** The columns of the file that the company's own bank wants. */
export function BankFormatCard({ format, canEdit }: { format: BankFormat; canEdit: boolean }) {
  const { t } = useI18n();
  const [f, setF] = useState(format);
  const save = useSave(() => api.put('/payroll/bank-format', f));
  const set = (i: number, part: Partial<BankFormat['columns'][number]>) => setF({ ...f, columns: f.columns.map((c, k) => (k === i ? { ...c, ...part } : c)) });
  const move = (i: number, by: number) => { const columns = [...f.columns]; [columns[i], columns[i + by]] = [columns[i + by], columns[i]]; setF({ ...f, columns }); };
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData()); }}>
      <Card title={t('paySetup.bankFile')}>
        <p className="hint">{t('bank.note')}</p>
        <div className="form">
          <Field label={t('bank.kind')}><select disabled={!canEdit} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value as 'Excel' })}><option value="Excel">Excel</option><option value="Csv">{t('bank.text')}</option></select></Field>
          {f.kind === 'Csv' && <Field label={t('bank.separator')}><select disabled={!canEdit} value={f.separator} onChange={(e) => setF({ ...f, separator: e.target.value })}><option value=",">,</option><option value=";">;</option><option value="|">|</option><option value={'\t'}>Tab</option></select></Field>}
          <Field label={t('bank.date')}><select disabled={!canEdit} value={f.dateFormat} onChange={(e) => setF({ ...f, dateFormat: e.target.value })}>{['yyyy-MM-dd', 'dd/MM/yyyy', 'dd-MM-yyyy', 'yyyyMMdd', 'ddMMyyyy'].map((d) => <option key={d}>{d}</option>)}</select></Field>
          {f.kind === 'Csv' && <Check name="hasHeadings" on={f.hasHeadings} onChange={(on) => setF({ ...f, hasHeadings: on })}>{t('bank.headings')}</Check>}
        </div>
        <h3>{t('bank.columns')}</h3>
        <ol className="bank-columns">{f.columns.map((c, i) => (
          <li key={i}>
            <select aria-label={t('bank.what')} disabled={!canEdit} value={c.field} onChange={(e) => set(i, { field: e.target.value as BankField, text: null })}>{fields.map((x) => <option key={x} value={x}>{t(`bank.field.${x}`)}</option>)}</select>
            <input aria-label={t('bank.heading')} placeholder={t('bank.heading')} disabled={!canEdit} maxLength={60} value={c.heading} onChange={(e) => set(i, { heading: e.target.value })} />
            {c.field === 'Text' && <input aria-label={t('bank.field.Text')} placeholder={t('bank.field.Text')} disabled={!canEdit} maxLength={100} value={c.text ?? ''} onChange={(e) => set(i, { text: e.target.value })} />}
            {canEdit && <span><button type="button" className="link" aria-label={t('bank.up')} disabled={i === 0} onClick={() => move(i, -1)}>↑</button><button type="button" className="link" aria-label={t('bank.down')} disabled={i === f.columns.length - 1} onClick={() => move(i, 1)}>↓</button>
              <button type="button" className="link" onClick={() => setF({ ...f, columns: f.columns.filter((_, k) => k !== i) })}>{t('remove')}</button></span>}
          </li>
        ))}</ol>
        {canEdit && <button type="button" onClick={() => setF({ ...f, columns: [...f.columns, { field: 'Text', heading: '', text: '' }] })}>{t('bank.addColumn')}</button>}
        <ErrorNote error={save.error} />
      </Card>
      {canEdit && <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>}
    </form>
  );
}
