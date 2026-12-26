export interface Connection {
  id: string;
  name: string;
  type: string;
  connectionString: string;
  isActive: boolean;
  tags?: string | null;
  createdAt: string;
  updatedAt: string;
  lastTestedAt?: string | null;
  lastTestResult?: string | null;
}

export function usesMessages(type?: string) {
  return type === 'RabbitMQ' || type === 'Kafka';
}

export function usesRecords(type?: string) {
  return type === 'Baseport' || type === 'TrailBase';
}
