# Angular app built here and served by nginx, which also proxies /api and /hubs to the API (same origin for the browser).

FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
RUN npx ng build --configuration production

FROM nginx:1.27-alpine
COPY nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /app/dist/pulsar-web/browser/ /usr/share/nginx/html/
