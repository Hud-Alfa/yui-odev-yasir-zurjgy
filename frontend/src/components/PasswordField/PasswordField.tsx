import { useState } from 'react'
import { texts } from '../../texts'
import { Icon } from '../Icon/Icon'
import { TextField, type TextFieldProps } from '../TextField/TextField'
import styles from './PasswordField.module.css'

interface PasswordFieldProps extends Omit<TextFieldProps, 'type' | 'action'> {
  autoComplete: 'current-password' | 'new-password'
}

export function PasswordField(props: PasswordFieldProps) {
  const [visible, setVisible] = useState(false)

  return (
    <TextField
      {...props}
      type={visible ? 'text' : 'password'}
      // Görünürken klavye parolayı düzeltmemeli veya yazım denetimine göndermemeli.
      autoCapitalize="none"
      autoCorrect="off"
      spellCheck={false}
      action={
        <button
          type="button"
          className={styles.toggle}
          aria-label={visible ? texts.password.hide : texts.password.show}
          onClick={() => setVisible(!visible)}
        >
          <Icon name={visible ? 'eyeOff' : 'eye'} />
        </button>
      }
    />
  )
}
