# RabbitMQ 4.3.8 (management) + MQTT plugin. Version pinned; verified with docker compose on 2026-12-07.
FROM rabbitmq:4.3.8-management
RUN rabbitmq-plugins enable --offline rabbitmq_mqtt
COPY rabbitmq.conf /etc/rabbitmq/conf.d/20-factorylab.conf
