import dayjs from 'dayjs'
import type {
  ApplicationStatus,
  EmployeeApplicationSortField,
} from '../../api/applications.types'

export const pageSize = 10

export type FilterFormValues = {
  minAmount?: number
  maxAmount?: number
  createdFrom?: dayjs.Dayjs
  createdTo?: dayjs.Dayjs
  minScore?: number
  maxScore?: number
  status?: ApplicationStatus
  sortBy: EmployeeApplicationSortField
  descending: boolean
}

// Значения фильтров, приведённые к строкам для query-параметров API.
export type FilterValues = Omit<
  FilterFormValues,
  'createdFrom' | 'createdTo'
> & {
  createdFrom?: string
  createdTo?: string
}

export function dateFilter(value?: string) {
  return value ? `${value}T00:00:00.000Z` : undefined
}
