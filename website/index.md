---
title: CloudShell Preview
description: Use infrastructure as code to define distributed applications in YAML, C#, TypeScript, JavaScript, Java, Go or Python. Explore live services in CloudShell’s self-hosted portal.
_layout: landing
_disableContribution: true
_disableToc: true
---

<div class="cs-landing">
  <section class="cs-hero" aria-labelledby="hero-title">
    <div class="cs-hero-copy">
      <div>
        <p class="cs-eyebrow"><span></span> CloudShell 0.1.0-preview.6</p>
        <h1 id="hero-title">Run your stack.<br><em>Inspect any service.</em></h1>
      </div>
      <div>
        <p class="cs-lead">CloudShell combines infrastructure as code with a self-hosted portal. Declare your stack in YAML or C# and inspect live services in one workspace.</p>
        <div class="cs-actions">
          <a class="cs-button cs-button-primary" href="tutorials/first-app.md">Build your first app <span aria-hidden="true">→</span></a>
          <a class="cs-button cs-button-secondary" href="get-started.md">Install the CLI</a>
        </div>
      </div>
    </div>
    <div class="cs-tour">
      <div class="cs-views" role="tablist" aria-label="Explore CloudShell">
        <button type="button" role="tab" id="view-workspace" aria-controls="panel-workspace" aria-selected="true">Workspace</button>
        <button type="button" role="tab" id="view-traces" aria-controls="panel-traces" aria-selected="false">Request trace</button>
        <button type="button" role="tab" id="view-runtime-environment" aria-controls="panel-runtime-environment" aria-selected="false">Replicas</button>
        <button type="button" role="tab" id="view-resource-graph" aria-controls="panel-resource-graph" aria-selected="false">Dependencies</button>
      </div>
      <div role="tabpanel" id="panel-workspace" aria-labelledby="view-workspace">
        <div class="cs-tour-caption">
          <p>Switch resources in the compact list. The dashboard opens beside it, with no trip back to the full list.</p>
          <div class="cs-switch" role="group" aria-label="Select a resource in the workspace preview" hidden>
            <button type="button" aria-controls="workspace-api" aria-pressed="true">API</button>
            <button type="button" aria-controls="workspace-frontend" aria-pressed="false">Frontend</button>
            <button type="button" aria-controls="workspace-sql-server" aria-pressed="false">SQL Server</button>
          </div>
        </div>
        <a id="workspace-api" href="../images/showcase-workspace-api.png"><img src="../images/showcase-workspace-api.png" alt="API selected beside its dashboard, with Logs, Traces, Health and other panels across the top" fetchpriority="high"></a>
        <a id="workspace-frontend" href="../images/showcase-workspace-frontend.png" hidden><img src="../images/showcase-workspace-frontend.png" alt="Frontend selected in the same list, with its panel links and dependency on the API visible" loading="lazy"></a>
        <a id="workspace-sql-server" href="../images/showcase-workspace-sql-server.png" hidden><img src="../images/showcase-workspace-sql-server.png" alt="SQL Server selected in the same list, with its Databases panel link, registered database and recent activity" loading="lazy"></a>
      </div>
      <div role="tabpanel" id="panel-traces" aria-labelledby="view-traces" hidden>
        <p class="cs-tour-caption">The first API call failed. The eight-span trace shows where the fallback took over.</p>
        <a href="../images/resource-dotnet-trace.png"><img src="../images/resource-dotnet-trace.png" alt="Eight frontend and API spans showing the failed call and successful fallback" loading="lazy"></a>
      </div>
      <div role="tabpanel" id="panel-runtime-environment" aria-labelledby="view-runtime-environment" hidden>
        <p class="cs-tour-caption">Follow the route from the SignalR frontend to the API and its three running replicas.</p>
        <a href="../images/resource-container-app-replicas.png"><img src="../images/resource-container-app-replicas.png" alt="Environment map connecting the SignalR frontend and API to three replicas" loading="lazy"></a>
      </div>
      <div role="tabpanel" id="panel-resource-graph" aria-labelledby="view-resource-graph" hidden>
        <p class="cs-tour-caption">Java and .NET publish to the same RabbitMQ broker. Follow the graph to the volume that stores its data.</p>
        <a href="../images/resource-rabbitmq-graph.png"><img src="../images/resource-rabbitmq-graph.png" alt="Java and .NET publishers connected to RabbitMQ and its data volume" loading="lazy"></a>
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
      <div><p class="cs-kicker">Infrastructure as code</p><h2 id="flow-title">Declare your stack. See it run.</h2></div>
      <p>Write YAML or use a launcher in C#, TypeScript, JavaScript, Java, Go or Python. Both describe the same resource graph.</p>
    </div>
    <ol class="cs-steps">
      <li><span>01</span><div><h3>Build</h3><p>Declare an API, a configuration store and the dependency between them.</p></div></li>
      <li><span>02</span><div><h3>Develop</h3><p>Run the graph close to the code with integrated configuration, endpoints, health, logs, traces, and lifecycle actions.</p></div></li>
      <li><span>03</span><div><h3>Host and operate</h3><p>Apply the same resource model to a standing environment whose providers own runtime state, policy, and operations.</p></div></li>
    </ol>
  </section>

  <section class="cs-cta" aria-labelledby="cta-title">
    <p class="cs-kicker">Preview 6</p>
    <h2 id="cta-title">Explore the refreshed Resource Manager.</h2>
    <p>Follow a request through your services, check each replica and reload the workspace while the Control Plane starts dependencies.</p>
    <div class="cs-actions"><a class="cs-button cs-button-light" href="preview-6.md">What’s new <span aria-hidden="true">→</span></a><a class="cs-button cs-button-ghost" href="resource-templates.md">Compare YAML and C#</a></div>
  </section>
</div>
