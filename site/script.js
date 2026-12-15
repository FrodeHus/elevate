// Enhance the static page. All feature stories and links remain available without JavaScript.
const picker = document.querySelector(".feature-picker");
const tabs = [...picker.querySelectorAll("[data-feature]")];
const panels = [...document.querySelectorAll("[data-panel]")];
const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
let activeTab;

function positionHighlight(animate = false) {
  if (!activeTab || picker.hidden) return;
  picker.classList.toggle("indicator-animated", animate);
  picker.style.setProperty("--tab-x", `${activeTab.offsetLeft}px`);
  picker.style.setProperty("--tab-y", `${activeTab.offsetTop}px`);
  picker.style.setProperty("--tab-width", `${activeTab.offsetWidth}px`);
  picker.style.setProperty("--tab-height", `${activeTab.offsetHeight}px`);
  picker.classList.add("has-indicator");
}

function selectFeature(tab, moveFocus = false) {
  const previousTab = activeTab;
  activeTab = tab;
  for (const item of tabs) {
    const selected = item === tab;
    item.setAttribute("aria-selected", String(selected));
    item.tabIndex = selected ? 0 : -1;
  }
  for (const panel of panels) {
    panel.getAnimations().forEach((animation) => animation.cancel());
    panel.hidden = panel.dataset.panel !== tab.dataset.feature;
    if (
      !panel.hidden &&
      previousTab &&
      previousTab !== tab &&
      !reducedMotion.matches
    ) {
      const direction = tabs.indexOf(tab) > tabs.indexOf(previousTab) ? 1 : -1;
      panel.animate(
        [
          { opacity: 0.7, transform: `translateX(${direction * 8}px)` },
          { opacity: 1, transform: "translateX(0)" },
        ],
        { duration: 280, easing: "cubic-bezier(0.22, 1, 0.36, 1)" },
      );
    }
  }
  positionHighlight(Boolean(previousTab));
  if (moveFocus) tab.focus();
}

picker.setAttribute("role", "tablist");
for (const tab of tabs) {
  tab.setAttribute("role", "tab");
  tab.setAttribute("aria-controls", `feature-${tab.dataset.feature}`);
  tab.addEventListener("click", () => selectFeature(tab));
  tab.addEventListener("keydown", (event) => {
    const index = tabs.indexOf(tab);
    let next;
    if (event.key === "ArrowRight") next = (index + 1) % tabs.length;
    if (event.key === "ArrowLeft")
      next = (index - 1 + tabs.length) % tabs.length;
    if (event.key === "Home") next = 0;
    if (event.key === "End") next = tabs.length - 1;
    if (next === undefined) return;
    event.preventDefault();
    selectFeature(tabs[next], true);
  });
}
for (const panel of panels) {
  panel.setAttribute("role", "tabpanel");
  panel.setAttribute("aria-labelledby", `tab-${panel.dataset.panel}`);
  panel.tabIndex = 0;
}
selectFeature(tabs[0]);
picker.hidden = false;
positionHighlight();
// Keep the highlight aligned when the tabs become a two-row layout or fonts resize.
new ResizeObserver(() => positionHighlight()).observe(picker);
for (const tab of tabs)
  new ResizeObserver(() => positionHighlight()).observe(tab);
reducedMotion.addEventListener("change", () => {
  if (reducedMotion.matches) {
    panels.forEach((panel) =>
      panel.getAnimations().forEach((animation) => animation.cancel()),
    );
  }
});

// Only offer copying when the browser can support it. The command remains selectable.
const copyButton = document.querySelector("[data-copy]");
const copyStatus = document.querySelector("#copy-status");
if (navigator.clipboard && window.isSecureContext) {
  copyButton.hidden = false;
  let resetTimer;
  copyButton.addEventListener("click", async () => {
    clearTimeout(resetTimer);
    try {
      await navigator.clipboard.writeText(
        document.getElementById(copyButton.dataset.copy).textContent,
      );
      copyButton.textContent = "Copied";
      copyStatus.textContent = "Command copied to clipboard.";
    } catch {
      copyButton.textContent = "Select command to copy";
      copyStatus.textContent =
        "Clipboard access is unavailable. Select the command and copy it manually.";
    }
    resetTimer = setTimeout(() => {
      copyButton.textContent = "Copy command";
    }, 3000);
  });
}

// Scroll story: one pinned stage whose scroll distance is split into six steps. Each step swaps
// the caption and the panel scene; progress inside a step types text and advances states.
const story = document.querySelector(".story");
if (story) {
  const BEATS = 6;
  const REASON = "Investigating sign-in alerts for INC-4471";
  const PROFILE_REASON = "Morning checks";
  const ACTIVATE =
    'elevate activate "Security Administrator" --duration 2h --reason "INC-4471 sign-in alerts"';
  const all = (selector) => [...story.querySelectorAll(selector)];
  const clamp = (value) => Math.min(1, Math.max(0, value));
  const steps = all(".story-steps li");
  const gated = all("[data-beats]");
  const fills = all("[data-fill]");
  const ticks = all(".story-ticks button");
  const platforms = all(".story-platform button");
  const activeRows = all(".ep-active");
  const findRows = all(".ep-find [data-name]");
  const findGroups = all(".ep-group");
  const panel = story.querySelector(".ep");
  const terminalOutput = story.querySelector(".ep-term-out");
  let beat = -1;
  let part = -1;

  // The same six steps as CLI commands. Output lines are illustrative, not the CLI's table.
  function terminalLines(b, q, { sending, done, extended }) {
    const command = (text, length = text.length) => [
      `$ ${text.slice(0, length)}`,
      "is-cmd",
    ];
    const status = done ? "active" : sending ? "activating…" : "planned";
    const tone = done ? "is-ok" : "";
    return [
      [
        command("elevate status"),
        ["Global Reader           Contoso   7 min left", "is-warn"],
        ["User Administrator      Contoso   2 h 40 min left", "is-ok"],
        ["Global Administrator    Contoso   awaiting approval"],
        ["1 request awaits your approval"],
      ],
      [
        command("elevate roles secur", q * 3),
        ...(q >= 7
          ? [
              ["Security Administrator  Contoso   8 h · MFA   eligible"],
              ["Security Reader         Contoso   8 h         eligible"],
              ["Security Operator       Fabrikam  4 h · MFA   eligible"],
            ]
          : []),
      ],
      [command(ACTIVATE, q * 10)],
      [
        command(ACTIVATE),
        ["Security Administrator  Contoso   active · 1 h 59 min left", "is-ok"],
      ],
      [
        command('elevate profiles run "Morning ops"'),
        ["Security Administrator      already active · skipped"],
        [`Intune Administrator        ${status}`, tone],
        [`Contributor                 ${status}`, tone],
        [`Key Vault Secrets Officer   ${status}`, tone],
      ],
      [
        command('elevate extend "Global Reader"', q * 7),
        ...(extended
          ? [["Global Reader           Contoso   active · clock restarted", "is-ok"]]
          : []),
      ],
    ][b];
  }

  function render(b, q) {
    if (b === beat && q === part) return;
    beat = b;
    part = q;
    steps.forEach((step, index) => (step.hidden = index !== b));
    gated.forEach((el) => (el.hidden = !el.dataset.beats.includes(b)));

    const typed = b === 1 ? "secur".slice(0, q) : "";
    for (const row of findRows) {
      row.hidden = !row.dataset.name.includes(typed);
      row.classList.toggle(
        "is-picked",
        typed.length === 5 && row.dataset.name === "security administrator",
      );
    }
    for (const group of findGroups)
      group.hidden = !group.querySelector("[data-name]:not([hidden])");

    const reason = b === 2 ? REASON.slice(0, q * 6) : "";
    const profileReason =
      b === 4 ? PROFILE_REASON.slice(0, Math.max(0, q - 1) * 4) : "";
    const state = {
      typing: b === 1,
      ready: reason === REASON || profileReason === PROFILE_REASON,
      sending: (b === 2 && q >= 9) || (b === 4 && q >= 6),
      done: b === 4 && q >= 8,
      extended: b === 5 && q >= 5,
    };
    story.dataset.state = Object.keys(state)
      .filter((key) => state[key])
      .join(" ");

    const active = activeRows.filter((row) => !row.hidden).length + 1;
    const text = {
      typed,
      title: b === 1 || b === 2 ? "All tenants" : "Active access",
      eligible: ((n) => `${n} role${n === 1 ? "" : "s"}`)(findRows.filter((row) => !row.hidden).length),
      active,
      contoso: b === 5 ? 5 : active,
      fabrikam: b === 5 ? 2 : "",
      time: state.extended ? "1 h 59 min" : "7 min",
      elapsed: b === 3 ? "1 h 59 min" : "1 h 12 min",
      reason,
      submit: state.sending ? "Activating…" : "Activate",
      profileReason,
      long: state.done ? "active" : "2 h",
      short: state.done ? "active" : "1 h",
      run: state.done ? "Activated" : state.sending ? "Activating…" : "Activate 3",
    };
    for (const el of fills) el.textContent = text[el.dataset.fill];
    story.querySelector(".ep-home").classList.toggle("is-selected", b === 0 || b === 3 || b === 5);
    story.querySelector(".ep-all").classList.toggle("is-selected", b === 1 || b === 2);
    story.querySelector(".ep-morning").classList.toggle("is-selected", b === 4);

    terminalOutput.replaceChildren(
      ...terminalLines(b, q, state).map(([line, tone]) => {
        const row = document.createElement("div");
        row.textContent = line;
        if (tone) row.className = tone;
        return row;
      }),
    );
  }

  function measure() {
    const rect = story.getBoundingClientRect();
    return { top: rect.top, travel: Math.max(1, rect.height - innerHeight) };
  }

  function sync() {
    const { top, travel } = measure();
    const span = clamp(-top / travel) * BEATS;
    story.style.setProperty(
      "--enter",
      clamp(1 - top / (innerHeight * 0.9)).toFixed(3),
    );
    ticks.forEach((tick, index) =>
      tick.style.setProperty("--fill", clamp(span - index).toFixed(3)),
    );
    const b = Math.min(BEATS - 1, Math.floor(span));
    render(b, Math.min(9, Math.floor((span - b) * 10)));
  }

  ticks.forEach((tick, index) =>
    tick.addEventListener("click", () => {
      const { top, travel } = measure();
      scrollTo({ top: scrollY + top + travel * ((index + 0.5) / BEATS) });
    }),
  );
  for (const button of platforms)
    button.addEventListener("click", () => {
      const platform = button.dataset.platform;
      panel.dataset.platform = platform;
      for (const other of platforms)
        other.setAttribute("aria-pressed", String(other === button));
      story.querySelector(".ep-gui").hidden = platform === "term";
      story.querySelector(".ep-term").hidden = platform !== "term";
    });

  let queued = false;
  const onScroll = () => {
    if (queued) return;
    queued = true;
    requestAnimationFrame(() => {
      queued = false;
      sync();
    });
  };
  story.classList.add("is-live");
  story.querySelector(".story-ticks").hidden = false;
  story.querySelector(".story-platform").hidden = false;
  addEventListener("scroll", onScroll, { passive: true });
  addEventListener("resize", onScroll);
  sync();
}
