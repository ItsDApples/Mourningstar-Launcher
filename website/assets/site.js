/* Mourningstar static site — no dependencies. */
(function () {
  'use strict';

  var header = document.querySelector('.site-header');
  var toggle = document.querySelector('.nav-toggle');

  function setMenu(open) {
    if (!header || !toggle) return;
    header.classList.toggle('is-open', open);
    toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
    document.body.classList.toggle('menu-open', open);
  }

  if (toggle) {
    toggle.addEventListener('click', function () {
      setMenu(!header.classList.contains('is-open'));
    });
    document.querySelectorAll('#mobile-nav a').forEach(function (link) {
      link.addEventListener('click', function () { setMenu(false); });
    });
    document.addEventListener('keydown', function (event) {
      if (event.key === 'Escape') setMenu(false);
    });
    window.addEventListener('resize', function () {
      if (window.innerWidth > 960) setMenu(false);
    });
  }

  function onScroll() {
    if (!header) return;
    header.classList.toggle('is-scrolled', window.scrollY > 12);
  }
  onScroll();
  window.addEventListener('scroll', onScroll, { passive: true });

  function fallbackCopy(text) {
    var area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.select();
    var ok = false;
    try { ok = document.execCommand('copy'); } catch (err) { ok = false; }
    document.body.removeChild(area);
    return ok;
  }

  document.querySelectorAll('[data-copy]').forEach(function (button) {
    var original = button.textContent;
    button.addEventListener('click', function () {
      var text = button.getAttribute('data-copy') || '';
      var done = function () {
        button.textContent = button.getAttribute('data-copied-label') || 'Copied';
        button.classList.add('is-copied');
        window.setTimeout(function () {
          button.textContent = original;
          button.classList.remove('is-copied');
        }, 1800);
      };
      if (navigator.clipboard && window.isSecureContext) {
        navigator.clipboard.writeText(text).then(done, function () {
          if (fallbackCopy(text)) done();
        });
      } else if (fallbackCopy(text)) {
        done();
      }
    });
  });

  // Compare small samples of the actual installer, including connection latency.
  async function sampleDownload(url) {
    var bytes = 128 * 1024;
    var start = performance.now();
    var controller = new AbortController();
    var timer = setTimeout(function () { controller.abort(); }, 2500);
    try {
      var response = await fetch(url, {
        headers: { Range: 'bytes=0-' + (bytes - 1) },
        cache: 'no-store', credentials: 'omit', redirect: 'error', signal: controller.signal
      });
      // Reject HTML/error pages and servers that ignore the range request.
      if (response.status !== 206 || !response.body) return 0;
      var reader = response.body.getReader();
      var total = 0;
      while (total < bytes) {
        var chunk = await reader.read();
        if (chunk.done) return 0;
        if (total === 0 && (chunk.value[0] !== 0x4d || chunk.value[1] !== 0x5a)) {
          // A stream chunk can split the two-byte Windows executable signature.
          if (chunk.value.length !== 1 || chunk.value[0] !== 0x4d) return 0;
          chunk = await reader.read();
          if (chunk.done || chunk.value[0] !== 0x5a) return 0;
          total = 1;
        }
        total += chunk.value.length;
      }
      return bytes / Math.max(1, performance.now() - start);
    } catch (_) {
      return 0;
    } finally {
      clearTimeout(timer);
      controller.abort();
    }
  }

  if (window.fetch && window.AbortController) {
    document.querySelectorAll('a[data-download-mirror]').forEach(function (link) {
      var pending = false;
      link.addEventListener('click', async function (event) {
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        if (pending) return;
        pending = true;
        link.setAttribute('aria-busy', 'true');
        var urls = [link.href, link.dataset.downloadMirror];
        try {
          var speeds = await Promise.all(urls.map(sampleDownload));
          window.location.assign(urls[speeds[1] > speeds[0] ? 1 : 0]);
        } finally {
          pending = false;
          link.removeAttribute('aria-busy');
        }
      });
    });
  }

  /* Gentle reveal for cards, skipped when the visitor prefers reduced motion. */
  var reduce = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (!reduce && 'IntersectionObserver' in window) {
    var targets = document.querySelectorAll(
      '.section-head, .feature-card, .shot, .download-card, .doc-card, .release-card, .signal-grid > div'
    );
    targets.forEach(function (el) { el.classList.add('reveal'); });
    var observer = new IntersectionObserver(function (entries) {
      entries.forEach(function (entry) {
        if (entry.isIntersecting) {
          entry.target.classList.add('is-visible');
          observer.unobserve(entry.target);
        }
      });
    }, { rootMargin: '0px 0px -8% 0px', threshold: 0.06 });
    targets.forEach(function (el) { observer.observe(el); });
  }
})();
