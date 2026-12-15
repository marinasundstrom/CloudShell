---
title: CloudShell Preview
description: Build, develop, and host distributed applications with a resource-oriented control plane and an integrated developer workflow.
_layout: landing
_disableContribution: true
_disableToc: true
---

<div class="cs-landing">
  <section class="cs-hero" aria-labelledby="hero-title">
    <div class="cs-hero-copy">
      <p class="cs-eyebrow"><span></span> CloudShell 0.1.0-preview.6</p>
      <h1 id="hero-title">Run your stack.<br><em>Trace a request.</em></h1>
      <p class="cs-lead">CloudShell is a self-hosted control plane for distributed applications. Start services locally, inspect live replicas and follow requests across services in one workspace.</p>
      <div class="cs-actions">
        <a class="cs-button cs-button-primary" href="tutorials/first-app.md">Build your first app <span aria-hidden="true">→</span></a>
        <a class="cs-button cs-button-secondary" href="get-started.md">Install the CLI</a>
      </div>
    </div>
    <div class="cs-tour">
      <div class="cs-views" role="tablist" aria-label="Explore CloudShell">
        <button type="button" role="tab" id="view-traces" aria-controls="panel-traces" aria-selected="true">Request trace</button>
        <button type="button" role="tab" id="view-runtime-environment" aria-controls="panel-runtime-environment" aria-selected="false">Replicas</button>
        <button type="button" role="tab" id="view-resource-graph" aria-controls="panel-resource-graph" aria-selected="false">Dependencies</button>
        <button type="button" role="tab" id="view-resources" aria-controls="panel-resources" aria-selected="false">Inventory</button>
      </div>
      <div role="tabpanel" id="panel-traces" aria-labelledby="view-traces">
        <a href="../images/showcase-traces.png"><img src="../images/showcase-traces.png" alt="CloudShell trace detail showing an eight-span frontend-to-API request with a failed attempt and successful fallback" loading="eager"></a>
        <p>The first API call failed. The eight-span trace shows where the fallback took over.</p>
      </div>
      <div role="tabpanel" id="panel-runtime-environment" aria-labelledby="view-runtime-environment" hidden>
        <a href="../images/showcase-runtime-environment.png"><img src="../images/showcase-runtime-environment.png" alt="CloudShell environment map showing a container app, its replica group, and three running replicas" loading="lazy"></a>
        <p>One SignalR API runs on three containers. Inspect the active revision and each replica behind the route.</p>
      </div>
      <div role="tabpanel" id="panel-resource-graph" aria-labelledby="view-resource-graph" hidden>
        <a href="../images/showcase-resource-graph.png"><img src="../images/showcase-resource-graph.png" alt="Java and .NET publishers connected to RabbitMQ and its data volume" loading="lazy"></a>
        <p>Java and .NET publish to the same RabbitMQ broker. Follow the graph to the volume that stores its data.</p>
      </div>
      <div role="tabpanel" id="panel-resources" aria-labelledby="view-resources" hidden>
        <a href="../images/showcase-resources.png"><img src="../images/showcase-resources.png" alt="CloudShell resource inventory showing the host, network and two running SignalR applications" loading="lazy"></a>
        <p>See the host and network alongside both running apps. Open a local endpoint or stop a service.</p>
      </div>
    </div>
  </section>

  <section class="cs-section cs-resources" aria-labelledby="resources-title">
    <div class="cs-section-heading">
      <div><p class="cs-kicker">Services and building blocks</p><h2 id="resources-title">What can you run?</h2></div>
      <p>Give an app a database, connect it to a queue and inspect each resource from the same workspace.</p>
    </div>
    <div class="cs-resource-grid">
      <article class="cs-resource-card"><span class="cs-card-index">01</span><h3>Applications</h3><p>.NET, JavaScript, Java, Go, Python, executables, and container apps.</p><a href="resources/applications.md">Application resources <span aria-hidden="true">→</span></a></article>
      <article class="cs-resource-card"><span class="cs-card-index">02</span><h3>Data & messaging</h3><p>SQL Server, RabbitMQ, configuration stores, secrets vaults, event brokers, and device registries.</p><a href="resources/data-services.md">Data and service resources <span aria-hidden="true">→</span></a></article>
      <article class="cs-resource-card"><span class="cs-card-index">03</span><h3>Platform</h3><p>Container hosts, networks, load balancers, DNS names, storage, volumes, and identities.</p><a href="resources/platform.md">Platform resources <span aria-hidden="true">→</span></a></article>
      <article class="cs-resource-card cs-resource-card-accent"><span class="cs-card-index">04</span><h3>Operations</h3><p>Health, lifecycle actions, endpoints, logs, traces, metrics, monitoring, usage, and activity.</p><a href="observability.md">See observability <span aria-hidden="true">→</span></a></article>
    </div>
  </section>

  <section class="cs-section cs-flow" aria-labelledby="flow-title">
    <div class="cs-section-heading">
      <div><p class="cs-kicker">One application model</p><h2 id="flow-title">From local development to self-hosting.</h2></div>
      <p>Define your services and dependencies once. Use that model on your laptop and on your own infrastructure.</p>
    </div>
    <ol class="cs-steps">
      <li><span>01</span><div><h3>Build</h3><p>Describe the distributed application with YAML, code-first launchers, resource templates, or the Control Plane API.</p></div></li>
      <li><span>02</span><div><h3>Develop</h3><p>Run the graph close to the code with integrated configuration, endpoints, health, logs, traces, and lifecycle actions.</p></div></li>
      <li><span>03</span><div><h3>Host and operate</h3><p>Apply the same resource model to a standing environment whose providers own runtime state, policy, and operations.</p></div></li>
    </ol>
  </section>

  <section class="cs-cta" aria-labelledby="cta-title">
    <p class="cs-kicker">Development and hosting, designed together</p>
    <h2 id="cta-title">Build and host your first environment.</h2>
    <p>Start with the integrated development flow, inspect the full application graph, and explore how CloudShell carries that model into a hosted environment.</p>
    <div class="cs-actions"><a class="cs-button cs-button-light" href="get-started.md">Get started <span aria-hidden="true">→</span></a><a class="cs-button cs-button-ghost" href="https://github.com/marinasundstrom/CloudShell">Contribute on GitHub</a></div>
  </section>
</div>
