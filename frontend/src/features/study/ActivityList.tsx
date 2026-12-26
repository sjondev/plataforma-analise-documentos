import { Link } from 'react-router-dom';
import { Icon } from '../../components/Icon';
import type { ActivityItem } from './api';
import { activityIcon, activityLink, formatActivityWhen } from './activity';
import styles from './ActivityList.module.css';

/** Lista do histórico: cada item leva de volta ao ponto em que a pessoa estava. */
export function ActivityList({ items }: { items: ActivityItem[] }) {
  return (
    <ul className={styles.list}>
      {items.map((item, i) => {
        const to = activityLink(item);
        const body = (
          <>
            <span className={styles.icon} aria-hidden="true">
              <Icon name={activityIcon[item.kind]} size={18} />
            </span>
            <span className={styles.text}>
              <strong>{item.description}</strong>
              <span>{[item.documentTitle, formatActivityWhen(item.at)].filter(Boolean).join(' · ')}</span>
            </span>
          </>
        );
        return (
          <li key={`${item.kind}-${item.at}-${i}`}>
            {to ? (
              <Link to={to} className={styles.item}>
                {body}
              </Link>
            ) : (
              <div className={styles.item}>{body}</div>
            )}
          </li>
        );
      })}
    </ul>
  );
}
