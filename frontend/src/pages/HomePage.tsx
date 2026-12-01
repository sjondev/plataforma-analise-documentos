import { useSession } from '../features/auth/useSession';
import { Card } from '../components/Card';
import { EmptyState } from '../components/EmptyState';
import { Icon, type IconName } from '../components/Icon';
import styles from './HomePage.module.css';

const roadmap: { icon: IconName; title: string; text: string }[] = [
  { icon: 'doc', title: 'Biblioteca de PDFs', text: 'Envie, organize em pastas e encontre qualquer documento.' },
  { icon: 'headphones', title: 'Ouvir o documento', text: 'Leitura em voz alta, com velocidade ajustável e a frase atual destacada.' },
  {
    icon: 'sparkle',
    title: 'Resumos e chat com IA',
    text: 'Pergunte sobre o PDF e receba respostas com a página de onde veio cada informação.',
  },
];

function greeting(date = new Date()) {
  const hour = date.getHours();
  if (hour < 12) return 'Bom dia';
  if (hour < 18) return 'Boa tarde';
  return 'Boa noite';
}

export function HomePage() {
  const { user } = useSession();
  const firstName = user?.displayName.trim().split(/\s+/)[0] ?? '';

  return (
    <div className={styles.page}>
      <header className={styles.header}>
        <p className={styles.eyebrow}>{greeting()}</p>
        <h1>Olá, {firstName}</h1>
      </header>

      <Card>
        <EmptyState icon={<Icon name="doc" size={26} />} title="Sua biblioteca ainda está vazia">
          O envio de PDFs chega na próxima etapa do projeto. Quando estiver pronto, seus documentos aparecem aqui.
        </EmptyState>
      </Card>

      <section aria-labelledby="em-breve" className={styles.section}>
        <h2 id="em-breve" className={styles.sectionTitle}>
          Em construção
        </h2>
        <ul className={styles.grid}>
          {roadmap.map((item) => (
            <li key={item.title} className={styles.item}>
              <span className={styles.itemIcon}>
                <Icon name={item.icon} />
              </span>
              <div>
                <h3>{item.title}</h3>
                <p>{item.text}</p>
              </div>
            </li>
          ))}
        </ul>
      </section>
    </div>
  );
}
