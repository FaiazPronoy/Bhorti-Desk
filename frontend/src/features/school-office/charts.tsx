import { useLanguage } from "../../i18n/LanguageProvider";
import { formatClockTime } from "../../i18n/formatNumber";

// Plain SVG charts, one series each. Bars are graphite; the one that matters (the latest
// hour) is pencil yellow. Every bar has a native tooltip, and each chart has a table.

interface HourCount {
  hour: string;
  applications: number;
}

// The report lists only hours that had an application. The quiet hours between them are
// put back, so the chart never draws two far apart hours side by side.
export function withQuietHours(hours: HourCount[]): HourCount[] {
  if (hours.length === 0) return [];
  const counts = new Map(hours.map((item) => [Date.parse(item.hour), item.applications]));
  const first = Date.parse(hours[0].hour);
  const last = Date.parse(hours[hours.length - 1].hour);
  const all: HourCount[] = [];
  for (let time = first; time <= last; time += 3_600_000) {
    all.push({ hour: new Date(time).toISOString(), applications: counts.get(time) ?? 0 });
  }
  return all;
}

export function HourlyBars({ hours: counted }: { hours: HourCount[] }) {
  const hours = withQuietHours(counted);
  const { t, number, language } = useLanguage();
  const width = 640;
  const height = 180;
  const top = 30;
  const bottom = 34;
  const max = Math.max(1, ...hours.map((item) => item.applications));
  const step = hours.length > 0 ? width / hours.length : width;
  const barWidth = Math.max(4, Math.min(28, step - 4));
  const plot = height - top - bottom;

  if (hours.length === 0) return <p className="chart__empty">{t("dashboard.noApplications")}</p>;

  return (
    <figure className="chart">
      <svg viewBox={`0 0 ${width} ${height}`} role="img" aria-label={t("dashboard.perHourLabel")}>
        <line x1="0" x2={width} y1={height - bottom} y2={height - bottom} className="chart__axis" />
        {hours.map((item, index) => {
          const barHeight = item.applications === 0 ? 0 : Math.max(2, (item.applications / max) * plot);
          const round = Math.min(4, barHeight, barWidth / 2);
          const x = index * step + (step - barWidth) / 2;
          const y = height - bottom - barHeight;
          const latest = index === hours.length - 1;
          const label = `${formatClockTime(item.hour, language)}: ${number(item.applications)}`;
          return (
            <g key={item.hour}>
              <title>{label}</title>
              {/* A taller invisible target, so the tooltip is easy to reach. */}
              <rect x={index * step} y={top} width={step} height={plot} fill="transparent" />
              <path
                className={latest ? "chart__bar chart__bar--accent" : "chart__bar"}
                d={`M${x} ${height - bottom}V${y + round}q0 ${-round} ${round} ${-round}h${barWidth - round * 2}q${round} 0 ${round} ${round}V${height - bottom}z`}
              />
              {(index === 0 || latest || index === Math.floor(hours.length / 2)) && (
                <text x={x + barWidth / 2} y={height - 8} textAnchor="middle" className="chart__tick">
                  {formatClockTime(item.hour, language)}
                </text>
              )}
              {latest && (
                <text x={x + barWidth / 2} y={y - 4} textAnchor="middle" className="chart__value">
                  {number(item.applications)}
                </text>
              )}
            </g>
          );
        })}
      </svg>
      <details className="chart__table">
        <summary>{t("dashboard.showTable")}</summary>
        <table>
          <thead>
            <tr>
              <th scope="col">{t("dashboard.hour")}</th>
              <th scope="col">{t("dashboard.applications")}</th>
            </tr>
          </thead>
          <tbody>
            {hours.map((item) => (
              <tr key={item.hour}>
                <td>{formatClockTime(item.hour, language)}</td>
                <td>{number(item.applications)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </details>
    </figure>
  );
}

// Each stage is a subset of the one before, so the stages are drawn as one bar each,
// sharing one scale, rather than stacked.
export function FunnelBars({ stages }: { stages: { label: string; value: number }[] }) {
  const { number } = useLanguage();
  const max = Math.max(1, stages[0]?.value ?? 1);
  return (
    <ol className="funnel">
      {stages.map((stage, index) => (
        <li key={stage.label} className="funnel__row" title={`${stage.label}: ${number(stage.value)}`}>
          <span className="funnel__label">{stage.label}</span>
          <span className="funnel__track">
            <span
              className={index === stages.length - 1 ? "funnel__fill funnel__fill--accent" : "funnel__fill"}
              style={{ width: `${(stage.value / max) * 100}%` }}
            />
          </span>
          <span className="funnel__value">{number(stage.value)}</span>
        </li>
      ))}
    </ol>
  );
}
