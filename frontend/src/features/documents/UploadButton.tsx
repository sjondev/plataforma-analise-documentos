import { useRef } from 'react';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { uploads } from './upload';

/** Abre o seletor de arquivos (no iPhone: Arquivos, iCloud Drive, etc.). Aceita vários PDFs de uma vez. */
export function UploadButton({ folderId = null, variant = 'primary' }: { folderId?: string | null; variant?: 'primary' | 'secondary' }) {
  const input = useRef<HTMLInputElement>(null);
  return (
    <>
      <input
        ref={input}
        type="file"
        accept="application/pdf,.pdf"
        multiple
        hidden
        data-testid="upload-input"
        onChange={(e) => {
          if (e.target.files?.length) uploads.add(e.target.files, folderId);
          e.target.value = '';
        }}
      />
      <Button variant={variant} icon={<Icon name="upload" size={18} />} onClick={() => input.current?.click()}>
        Enviar PDF
      </Button>
    </>
  );
}
