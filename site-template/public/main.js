import ravenLanguage from './raven-language.js';

const initializeTour = () => {
  const tabs = [...document.querySelectorAll('.cs-views [role="tab"]')];
  const select = (selected) => {
    for (const tab of tabs) {
      const active = tab === selected;
      tab.setAttribute('aria-selected', String(active));
      tab.tabIndex = active ? 0 : -1;
      document.getElementById(tab.getAttribute('aria-controls')).hidden = !active;
    }
  };

  tabs.forEach((tab, index) => {
    tab.addEventListener('click', () => select(tab));
    tab.addEventListener('keydown', (event) => {
      const next = {
        ArrowLeft: (index + tabs.length - 1) % tabs.length,
        ArrowRight: (index + 1) % tabs.length,
        Home: 0,
        End: tabs.length - 1
      }[event.key];
      if (next === undefined) return;
      event.preventDefault();
      select(tabs[next]);
      tabs[next].focus();
    });
  });
  select(tabs[0]);

  const picker = document.querySelector('.cs-switch');
  if (!picker) return;
  const resources = picker.querySelectorAll('button');
  for (const resource of resources) {
    resource.addEventListener('click', () => {
      for (const button of resources) {
        const active = button === resource;
        button.setAttribute('aria-pressed', String(active));
        document.getElementById(button.getAttribute('aria-controls')).hidden = !active;
      }
    });
  }
  picker.hidden = false;
};

const initializePrimaryNavigationLinks = () => {
  const destinations = new Map([
    ['Get started', 'get-started.html'],
    ['Concepts', 'concepts.html']
  ]);

  const enhance = () => {
    const relativeRoot = document.querySelector('meta[name="docfx:rel"]')?.content ?? '';

    document.querySelectorAll('#navbar .navbar-nav > .nav-item.dropdown').forEach((item) => {
      const toggle = item.querySelector(':scope > .dropdown-toggle');
      const label = toggle?.textContent?.replace(/\s+/g, ' ').trim();
      const href = destinations.get(label);
      if (!toggle || !href || item.querySelector(':scope > .cs-nav-parent-link')) return;

      const link = document.createElement('a');
      link.className = 'nav-link cs-nav-parent-link';
      link.href = `${relativeRoot}${href}`;
      link.textContent = label;

      if (toggle.classList.contains('active')) {
        link.classList.add('active');
        toggle.classList.remove('active');
      }

      if (new URL(link.href, window.location.href).pathname === window.location.pathname) {
        link.classList.add('active');
        link.setAttribute('aria-current', 'page');
      }

      toggle.classList.add('cs-nav-menu-toggle');
      toggle.setAttribute('aria-label', `Open ${label} menu`);
      toggle.innerHTML = `<span class="visually-hidden">Open ${label} menu</span>`;
      item.insertBefore(link, toggle);
    });
  };

  const navbar = document.querySelector('#navbar');
  if (!navbar) return;

  enhance();
  new MutationObserver(enhance).observe(navbar, { childList: true, subtree: true });
};

export default {
  configureHljs: hljs => hljs.registerLanguage('raven', ravenLanguage),
  defaultTheme: 'light',
  iconLinks: [
    {
      icon: 'github',
      href: 'https://github.com/marinasundstrom/CloudShell',
      title: 'CloudShell on GitHub'
    }
  ],
  start: () => {
    initializePrimaryNavigationLinks();
    initializeTour();
  }
};
