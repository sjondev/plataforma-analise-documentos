import { useMutation } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { errorMessage } from '../../services/api/errors';
import { downloadFile, type ExportFormat } from './api';
import styles from './Study.module.css';

/** Baixar em Markdown ou PDF (o arquivo é gerado pela API, com documento, modelo e versão do prompt). */
export function ExportButtons({ urlFor }: { urlFor: (format: ExportFormat) => string }) {
  const download = useMutation({ mutationFn: (format: ExportFormat) => downloadFile(urlFor(format)) });
  return (
    <div className={styles.exportRow}>
      <span className={styles.small}>Baixar:</span>
      <Button
        variant="secondary"
        icon={<Icon name="download" size={16} />}
        loading={download.isPending && download.variables === 'Pdf'}
        onClick={() => download.mutate('Pdf')}
      >
        PDF
      </Button>
      <Button
        variant="secondary"
        icon={<Icon name="download" size={16} />}
        loading={download.isPending && download.variables === 'Md'}
        onClick={() => download.mutate('Md')}
      >
        Markdown
      </Button>
      {download.isError && <Alert tone="danger">{errorMessage(download.error)}</Alert>}
    </div>
  );
}
