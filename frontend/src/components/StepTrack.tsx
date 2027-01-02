type StepTrackProps = {
  steps: string[]
  current: number // índice del paso actual
  label: string
}

// Línea de pasos horizontal, como las marcas de piso de una bodega.
export default function StepTrack({ steps, current, label }: StepTrackProps) {
  return (
    <ol className="step-track" aria-label={label}>
      {steps.map((step, index) => (
        <li
          key={step}
          className={index < current ? 'done' : undefined}
          aria-current={index === current ? 'step' : undefined}
        >
          {step}
          {index !== current && <span className="sr-only">{index < current ? ', cumplido' : ', pendiente'}</span>}
        </li>
      ))}
    </ol>
  )
}
