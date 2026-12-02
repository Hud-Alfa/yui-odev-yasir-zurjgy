import styles from './Icon.module.css'

const circle = 'M17.5 10a7.5 7.5 0 1 1-15 0 7.5 7.5 0 0 1 15 0Z'
const eye = 'M2 10s3-5 8-5 8 5 8 5-3 5-8 5-8-5-8-5ZM12.5 10a2.5 2.5 0 1 1-5 0 2.5 2.5 0 0 1 5 0Z'

const paths = {
  arrowIn: 'M14.5 5.5l-9 9M5.5 8v6.5H12',
  arrowOut: 'M5.5 14.5l9-9M8 5.5h6.5V12',
  chart: 'M3.5 16.5h13M6.5 13.5v-4M10 13.5v-8M13.5 13.5V11',
  check: `${circle}M6.75 10.25 9 12.5l4.25-4.75`,
  chevronDown: 'M5.5 8 10 12.5 14.5 8',
  chevronLeft: 'M12 5.5 7.5 10l4.5 4.5',
  chevronUp: 'M5.5 12 10 7.5l4.5 4.5',
  clock: `${circle}M10 6v4l2.75 1.75`,
  close: 'M5.5 5.5l9 9M14.5 5.5l-9 9',
  edit: 'M12.5 4.5l3 3L7 16H4v-3ZM10.5 6.5l3 3',
  home: 'M3.5 9 10 3.5 16.5 9M5 7.75V16h10V7.75M8.25 16v-4.5h3.5V16',
  error: `${circle}M10 6.5v4M10 13.25v.01`,
  eye,
  eyeOff: `${eye}M4 3l12 14`,
  info: `${circle}M10 9.5v4M10 6.75v.01`,
  lock: 'M6.5 9h7a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2h-7a2 2 0 0 1-2-2v-4a2 2 0 0 1 2-2ZM7 9V6.5a3 3 0 0 1 6 0V9',
  mail: 'M4.5 4.5h11a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2h-11a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2ZM3 6l7 5 7-5',
  moon: 'M16.5 11.8A7 7 0 0 1 8.2 3.5a7 7 0 1 0 8.3 8.3Z',
  pause: `${circle}M8.25 7.5v5M11.75 7.5v5`,
  plus: 'M10 4v12M4 10h12',
  signIn: 'M12 3h3a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2h-3M8.5 6.5 12 10l-3.5 3.5M12 10H3',
  signOut: 'M8 17H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3M13 13.5l3.5-3.5L13 6.5M16.5 10H8',
  sun: 'M13.25 10a3.25 3.25 0 1 1-6.5 0 3.25 3.25 0 0 1 6.5 0ZM10 2v1.5M10 16.5V18M2 10h1.5M16.5 10H18M4.3 4.3l1.1 1.1M14.6 14.6l1.1 1.1M15.7 4.3l-1.1 1.1M5.4 14.6l-1.1 1.1',
  user: 'M13 6.5a3 3 0 1 1-6 0 3 3 0 0 1 6 0ZM4 17a6 6 0 0 1 12 0',
  wallet: 'M14.5 8V4H5a2 2 0 0 0 0 4M3 6v8a2 2 0 0 0 2 2h12V8H5M14 12v.01',
  warning: 'M10 3l7.5 13.5h-15ZM10 8v4M10 14v.01',
}

export type IconName = keyof typeof paths

/** Süs sayılır; anlamı yanındaki metin veya düğmenin adı taşır. */
export function Icon({ name }: { name: IconName }) {
  return (
    <svg className={styles.icon} viewBox="0 0 20 20" aria-hidden="true">
      <path d={paths[name]} />
    </svg>
  )
}
