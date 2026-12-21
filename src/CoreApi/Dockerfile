# Build context = thư mục gốc repo (docker-compose.yml đặt context: .)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/CoreApi/CoreApi.csproj ./
RUN dotnet restore
COPY src/CoreApi/ ./
RUN dotnet publish -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./
# Widget và trang /ai-admin là file tĩnh, lõi phục vụ ở /widget và /ai-admin
COPY src/ChatWidget/ /app/widget/
COPY src/AdminUi/ /app/ai-admin/
COPY sample-data/ /app/sample-data/
ENV ASPNETCORE_URLS=http://+:8080 \
    WIDGET_DIR=/app/widget \
    ADMIN_UI_DIR=/app/ai-admin \
    SAMPLE_DATA_PATH=/app/sample-data \
    SELF_TEST_CSV=/app/sample-data/test-cases/bo-40-cau-test.csv
EXPOSE 8080
ENTRYPOINT ["dotnet", "CoreApi.dll"]
