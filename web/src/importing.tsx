import { useState, type ReactNode } from 'react';
import { api, download } from './api';
import { useI18n } from './i18n';
import { Field, FormDialog, useMessage, useSend } from './ui';

type Result = { rows: number; known?: number; isSaved: boolean; problems: { row: number; column: string | null; code: string; message: string }[] };

/** Takes an Excel file in two steps: first it is only checked, then it is saved. The address has "/import" and "/template.xlsx" below it. */
export function ImportExcel({ path, note, onClose }: { path: string; note?: ReactNode; onClose: () => void }) {
  const { t, label } = useI18n();
  const message = useMessage();
  const [file, setFile] = useState<File>();
  const [checked, setChecked] = useState<Result>();
  const send = useSend((save: boolean) => { const form = new FormData(); form.append('file', file!); return api.post<Result>(`${path}/import?save=${save}`, form); },
    (r) => { if (r.isSaved) { message(t('asset.importedN', { n: r.rows })); onClose(); } else setChecked(r); });
  const ready = checked && checked.problems.length === 0 && checked.rows > 0;
  return (
    <FormDialog title={t('importExcel')} submit={ready ? t('asset.addN', { n: checked.rows }) : t('checkFile')} onClose={onClose} error={send.error} busy={send.isPending || !file} onSubmit={() => send.mutate(!!ready)}>
      <p className="wide">{note} {t('importNote')} <button type="button" className="link" onClick={() => download(`${path}/template.xlsx`, 'template.xlsx')}>{t('getTemplate')}</button></p>
      <div className="wide"><Field label={t('excelFile')}><input type="file" accept=".xlsx" required onChange={(e) => { setFile(e.target.files?.[0]); setChecked(undefined); }} /></Field></div>
      {checked && (checked.problems.length > 0 ? <ul className="wide requests">{checked.problems.slice(0, 100).map((p, i) => <li key={i}><b>{t('row', { n: p.row })}</b><span>{p.column && `${p.column}: `}{label(`error.${p.code}`, p.message)}</span></li>)}</ul>
        : <p className="wide notice">{checked.rows === 0 && !checked.known ? t('asset.fileIsEmpty') : t('fileIsClean', { n: checked.rows })}{!!checked.known && ` ${t('importKnown', { n: checked.known })}`}</p>)}
    </FormDialog>
  );
}
