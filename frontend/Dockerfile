# Teslim imajı: Vite çıktısı, root olmayan nginx ile statik sunulur. VITE_API_URL zorunlu build argümanıdır.
FROM node:24.23.0-alpine3.24@sha256:da569d43a16b0fb87cfd57abdbf55e8bf7175a19683ebca4328bbddb68061a4c AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
ARG VITE_API_URL
# CSP'ye yalnızca origin girer; yol, sorgu veya boşluk CSP'yi bozar.
RUN echo "$VITE_API_URL" | grep -Eq '^https?://[A-Za-z0-9.:-]+$' \
    || { echo "VITE_API_URL must be an origin such as http://localhost:8081" >&2; exit 1; }
RUN npm run build \
    && sed "s|__API_ORIGIN__|$VITE_API_URL|" nginx.conf > /app/default.conf

FROM nginx/nginx-unprivileged:1.30.8-alpine3.24@sha256:00dd7b9d89a7683b2681184cbaa9535aa98d93d3a138ddd9ad323a16f000e35c AS web
COPY --from=build /app/default.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080
