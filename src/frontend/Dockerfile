# Provisional frontend (static page). Phase 6 replaces this with the Angular build.

# SignalR browser client for the provisional page, served from our own origin (no CDN).
FROM node:24-alpine AS signalr
WORKDIR /s
RUN npm install --no-audit --no-fund @microsoft/signalr@10

FROM nginx:1.27-alpine
COPY nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY html/ /usr/share/nginx/html/
COPY --from=signalr /s/node_modules/@microsoft/signalr/dist/browser/signalr.min.js /usr/share/nginx/html/signalr.min.js
